using Microsoft.AspNetCore.Identity;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Media;
namespace OurChapter.Infrastructure.Governance;

internal sealed class OperationsAdmin(OurChapterDbContext db, Actor actor, TimeProvider clock, IAtomic atomic,
    StorageMaintenance storage, Operations operations) : IOperationsAdmin
{
    private Task<bool> Allowed(string grant, CancellationToken ct) => db.UserClaims.AnyAsync(c => c.UserId == actor.User &&
        c.ClaimType == "permission" && c.ClaimValue == grant, ct);

    public async Task<List<JobView>> Jobs(Guid? id, string? kind, string? state, int offset, CancellationToken ct)
    {
        var query = db.Jobs.AsNoTracking().Where(x => (id == null || x.Id == id) && (kind == null || x.Kind == kind));
        query = state switch
        {
            null => query,
            "running" => query.Where(x => x.Lease != null && !x.CancelRequested),
            "completed" => query.Where(x => x.Done && !x.Cancelled),
            "failed" => query.Where(x => x.Failed),
            "cancelled" => query.Where(x => x.Cancelled),
            "cancel-requested" => query.Where(x => x.CancelRequested && !x.Cancelled),
            "pending" or "retry-scheduled" => query.Where(x => !x.Done && !x.Failed && x.Lease == null && (x.Attempts == 0) == (state == "pending")),
            _ => throw new Rule("invalid")
        };
        return (await query.OrderByDescending(x => x.Created).ThenByDescending(x => x.Id).Skip(Math.Max(offset, 0)).Take(50).ToListAsync(ct))
            .Select(x => new JobView(x.Id, x.Kind, x.State, x.Attempts, x.MaxAttempts, x.Progress, x.Failure, x.Created, x.Started, x.Completed, x.Due)).ToList();
    }
    public Task Cancel(Guid id, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(await Allowed("jobs.manage", ct), "denied", 403);
        var job = Found(await db.Jobs.SingleOrDefaultAsync(x => x.Id == id, ct));
        if (job.Kind is "backup" or "restore-check") Require(await Allowed("backup.manage", ct), "denied", 403);
        job.Cancel(clock.GetUtcNow());
        if (job.Kind == "export") (await db.Publications.SingleOrDefaultAsync(p => p.Id == job.Target && p.State == "queued", ct))?.Revoke();
        db.Audits.Add(new Audit { UserId = actor.User, Action = "admin.cancel", Target = id, At = clock.GetUtcNow() });
        return true;
    }, ct);
    public string[] Grants() => ["accounts.manage", "couples.read", "platform.read", "settings.manage", "audit.read", "support.manage",
        "catalog.manage", "jobs.retry", "jobs.manage", "storage.manage", "backup.manage", "permissions.manage", "security.read", "search.manage"];
    private IQueryable<IdentityUserClaim<Guid>> Permissions(Guid id) =>
        db.UserClaims.Where(c => c.UserId == id && c.ClaimType == "permission");
    public async Task<PermissionSet> Permissions(Guid id, CancellationToken ct)
    {
        var version = Found(await db.Users.Where(u => u.Id == id && u.EmailConfirmed && !u.ErasureRequested).Select(u => u.ConcurrencyStamp).SingleOrDefaultAsync(ct));
        return new(await Permissions(id).OrderBy(c => c.ClaimValue).Select(c => c.ClaimValue!).ToArrayAsync(ct), version);
    }
    public Task<PermissionSet> Assign(Guid id, PermissionSet changes, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(id != actor.User && await Allowed("permissions.manage", ct), "denied", 403);
        var existing = await Permissions(id, ct);
        Require(existing.Version == changes.Version, "conflict", 409);
        var mine = await Permissions(actor.User).Select(c => c.ClaimValue!).ToListAsync(ct);
        var requested = Found(changes.Permissions).Distinct().Order().ToArray();
        var changed = existing.Permissions.Except(requested).Concat(requested.Except(existing.Permissions)).ToArray();
        Require(changed.All(g => g != "permissions.manage" && Grants().Contains(g) && mine.Contains(g)), "denied", 403);
        var user = Found(await db.Users.SingleOrDefaultAsync(u => u.Id == id && !u.Suspended, ct));
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        db.UserClaims.RemoveRange(await Permissions(id).Where(c => !requested.Contains(c.ClaimValue!)).ToListAsync(ct));
        foreach (var grant in requested.Except(existing.Permissions))
            db.UserClaims.Add(new() { UserId = id, ClaimType = "permission", ClaimValue = grant });
        db.Audits.Add(new Audit { UserId = actor.User, Target = id, At = clock.GetUtcNow(), Action = "admin.permissions", Fields = string.Join(",", changed) });
        db.Audits.Add(new Audit { UserId = id, At = clock.GetUtcNow(), Action = "permissions.changed" });
        return new PermissionSet(requested, user.ConcurrencyStamp);
    }, ct);

    public async Task<StorageHealth> Storage(CancellationToken ct) =>
        new(await db.Artifacts.CountAsync(x => x.Published, ct), await db.Artifacts.CountAsync(x => !x.Published, ct),
            await db.Artifacts.CountAsync(x => x.Fault == "missing", ct), await db.Artifacts.CountAsync(x => x.Fault == "checksum", ct),
            await db.Artifacts.MaxAsync(x => x.Verified, ct));
    public async Task<SecurityCount[]> Security(CancellationToken ct)
    {
        Require(await Allowed("security.read", ct), "denied", 403);
        var since = clock.GetUtcNow().AddDays(-1);
        return await db.Audits.AsNoTracking().Where(a => a.SpaceId == null && a.At >= since &&
            (a.Action == "security.rate" || a.Action == "security.denied" || a.Action == "refresh.reuse" ||
             a.Action == "permissions.changed" || a.Action == "login.failed" || a.Action == "recovery.failed" || a.Action == "reset.failed"))
            .GroupBy(a => a.Action).Select(g => new SecurityCount(g.Key, g.Count())).ToArrayAsync(ct);
    }

    public Task<Receipt> Rebuild(Guid space, Guid operation, CancellationToken ct) =>
        Maintenance("search-rebuild", "search.manage", space, operation, ct);
    public Task<Receipt> Reconcile(Guid operation, CancellationToken ct) =>
        Maintenance("reconcile", "storage.manage", null, operation, ct);
    private Task<Receipt> Maintenance(string kind, string grant, Guid? space, Guid operation, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(operation != Guid.Empty && await Allowed(grant, ct), "denied", 403);
        Require(space == null || await db.Spaces.AnyAsync(s => s.Id == space && !s.Restricted, ct), "missing", 404);
        var prior = await db.Jobs.SingleOrDefaultAsync(j => j.Kind == kind && j.Target == operation, ct);
        if (prior != null)
        {
            Require(prior.UserId == actor.User && prior.SpaceId == space, "conflict", 409);
            return new Receipt(prior.Id);
        }
        var job = new Job
        {
            Kind = kind,
            SpaceId = space,
            UserId = actor.User,
            SessionId = actor.Session,
            Due = clock.GetUtcNow(),
            Target = operation,
            OperationId = operation
        };
        db.Jobs.Add(job);
        return new Receipt(job.Id);
    }, ct);
    public Task<StorageUsage> Usage(CancellationToken ct) => storage.Usage(actor.Space, actor.User, ct);
    public Task<List<StorageUsage>> History(CancellationToken ct) => db.Set<DailyUsage>().Where(x => x.SpaceId == actor.Space && x.UserId == actor.User)
        .OrderByDescending(x => x.Day).Take(90).Select(x => new StorageUsage(x.Day, x.Originals, x.Derivatives, x.Artifacts, x.Temporary, x.Retained, x.Referenced)).ToListAsync(ct);
    public Task<Receipt> Regenerate(Guid id, int version, Guid operation, CancellationToken ct) => atomic.Run(async () =>
    {
        var (row, replay) = await operations.Start(operation, "derivatives", new { id, version }, ct, true);
        if (!replay)
        {
            Require(await db.Assets.AnyAsync(a => a.SpaceId == actor.Space && a.Id == id && a.Version == version && a.Deleted == null &&
                a.Scope == "shared" && a.State == "ready" && a.Kind == "photo", ct), "media.unavailable", 404);
            operations.Enqueue(row);
        }
        return new Receipt(row.Id);
    }, ct);
}
