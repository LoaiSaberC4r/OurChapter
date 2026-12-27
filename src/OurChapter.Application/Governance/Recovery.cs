using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
namespace OurChapter.Application.Governance;

public sealed record RemovalInput(string Kind, Guid Target, int Version, Guid? Replacement = null);
public sealed record DeletedItem(Guid Id, Guid Target, string Kind, string State, DateTimeOffset Due, int Version, Guid? ProposedBy = null, Guid? Requester = null, string? Mime = null, string? MediaKind = null, long? Size = null, bool? Voice = null, string? Title = null, DateOnly? MemoryDate = null, int? TargetVersion = null);
public sealed record Dependencies(bool CouplePhoto, Guid[] Memories, Guid[] Categories, Guid[] Books);
public sealed record PrivacyInput(string Kind, Guid Target, int? WithdrawUploadVersion = null);
public sealed record PrivacyResult(Guid Id, DateTimeOffset At, string State);
public sealed class Recovery(IStore db, Actor actor, IAtomic atomic, TimeProvider time) : ISlice
{
    public async Task<List<DeletedItem>> Deleted(int offset, CancellationToken ct, string? kind = null)
    {
        Require(kind is null or "" or "media" or "memory" or "category" or "book" or "space");
        var rows = await db.Deletions.AsNoTracking()
            .Where(d => d.SpaceId == actor.Space && !d.Closed && (string.IsNullOrEmpty(kind) || d.Kind == kind))
            .OrderBy(d => d.Due).ThenBy(d => d.Id)
            .Skip(Math.Max(offset, 0)).Take(50)
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var mediaIds = rows.Where(x => x.Kind == "media").Select(x => x.Target).Distinct().ToArray();
        var memoryIds = rows.Where(x => x.Kind == "memory").Select(x => x.Target).Distinct().ToArray();
        var categoryIds = rows.Where(x => x.Kind == "category").Select(x => x.Target).Distinct().ToArray();
        var bookIds = rows.Where(x => x.Kind == "book").Select(x => x.Target).Distinct().ToArray();

        var assets = mediaIds.Length == 0
            ? []
            : await db.Assets.AsNoTracking()
                .Where(x => x.SpaceId == actor.Space && mediaIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Mime, x.Kind, x.Size, x.Voice })
                .ToDictionaryAsync(x => x.Id, ct);
        var memories = memoryIds.Length == 0
            ? []
            : await db.Memories.AsNoTracking()
                .Where(x => x.SpaceId == actor.Space && memoryIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Title, x.Date, x.Version })
                .ToDictionaryAsync(x => x.Id, ct);
        var isArabic = actor.Language == "ar";
        var categories = categoryIds.Length == 0
            ? []
            : await db.Categories.AsNoTracking()
                .Where(x => x.SpaceId == actor.Space && categoryIds.Contains(x.Id))
                .Select(x => new { x.Id, Name = isArabic ? x.Arabic ?? x.Name : x.Name })
                .ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var books = bookIds.Length == 0
            ? []
            : await db.Books.AsNoTracking()
                .Where(x => x.SpaceId == actor.Space && bookIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Title })
                .ToDictionaryAsync(x => x.Id, x => x.Title, ct);

        return rows.Select(d =>
        {
            var asset = d.Kind == "media" ? assets.GetValueOrDefault(d.Target) : null;
            var memory = d.Kind == "memory" ? memories.GetValueOrDefault(d.Target) : null;
            var title = memory != null ? memory.Title
                : d.Kind == "category" ? categories.GetValueOrDefault(d.Target)
                : d.Kind == "book" ? books.GetValueOrDefault(d.Target)
                : null;
            return new DeletedItem(
                d.Id,
                d.Target,
                d.Kind,
                d.State,
                d.Due,
                d.Version,
                d.ProposedBy,
                d.Requester,
                asset?.Mime,
                asset?.Kind,
                asset?.Size,
                asset?.Voice,
                title,
                memory?.Date, memory?.Version);
        }).ToList();
    }

    public Task<Receipt> Delete(RemovalInput data, CancellationToken ct) => atomic.Run(() => DeleteCore(data, ct), ct);
    internal async Task<Receipt> DeleteCore(RemovalInput data, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        switch (data.Kind)
        {
            case "space":
                Require(data.Target == actor.Space && await db.Members.CountAsync(x => x.SpaceId == actor.Space, ct) == 2, "partner.required", 409);
                var space = await db.Spaces.SingleAsync(s => s.Id == actor.Space, ct);
                space.Expect(data.Version);
                var full = Deletion.Start(actor.Space, actor.Space, actor.User, "space", now);
                full.Propose(actor.User, 1);
                db.Deletions.Add(full);
                db.Approvals.Add(new(full.Id, actor.User));
                await Journey.Activity.Partner(db, actor, "approval", full.Id, now, ct);
                return new Receipt(full.Id, full.Version);
            case "category":
                var category = Found(await db.Categories.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == data.Target, ct));
                if (data.Replacement is Guid replacement)
                    Require(replacement != category.Id && await db.Categories.AnyAsync(x => x.SpaceId == actor.Space &&
                        x.Id == replacement && x.Deleted == null, ct), "categories.invalid");
                var linked = await db.Memories.Include(x => x.Categories).Where(x => x.SpaceId == actor.Space &&
                    x.Categories.Any(c => c.CategoryId == category.Id)).ToListAsync(ct);
                foreach (var memory in linked) memory.Detach(category.Id, data.Replacement, actor.User, now);
                category.Delete(data.Version, now);
                break;
            case "memory":
                Found(await db.Memories.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == data.Target, ct)).Delete(data.Version, now);
                break;
            case "book":
                Found(await db.Books.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == data.Target, ct)).Delete(data.Version, now);
                break;
            case "media":
                var asset = Found(await db.Assets.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == data.Target && x.Scope == "shared", ct));
                await Independent(db, actor.Space, asset.Id, ct);
                asset.Delete(data.Version, now);
                break;
            default: throw new Rule("invalid");
        }
        if (data.Kind is "memory" or "book") await Journey.Activity.Partner(db, actor, data.Kind, data.Target, now, ct);
        var request = Deletion.Start(actor.Space, data.Target, actor.User, data.Kind, now);
        db.Deletions.Add(request);
        db.Jobs.Add(new Job { Target = request.Id, Kind = "purge", UserId = actor.User, SpaceId = actor.Space, Due = request.Due });
        await Revoke(ct);
        return new Receipt(request.Id);
    }
    public static async Task Independent(IStore db, Guid space, Guid id, CancellationToken ct)
    {
        Require(!await db.Spaces.AnyAsync(x => x.Id == space && x.PhotoId == id, ct) &&
            !await db.Memories.AnyAsync(x => x.SpaceId == space && (x.Photos.Any(p => p.AssetId == id) || x.Extras.Contains(id)), ct), "dependency", 409);
    }
    public async Task<Dependencies> References(Guid id, CancellationToken ct)
    {
        await Assets.RequireReady(db, actor.Space, [id], null, ct);
        var memories = await db.Memories.Where(x => x.SpaceId == actor.Space &&
            (x.Photos.Any(p => p.AssetId == id) || x.Extras.Contains(id))).Select(x => x.Id).ToArrayAsync(ct);
        var categories = await db.Categories.Where(x => x.SpaceId == actor.Space && x.Deleted == null && x.Image == id)
            .Select(x => x.Id).ToArrayAsync(ct);
        var books = new HashSet<Guid>();
        var revisions = db.Revisions.Where(x => x.SpaceId == actor.Space && db.Books.Any(b => b.SpaceId == actor.Space &&
            b.Id == x.BookId && b.Deleted == null)).Select(x => new { x.BookId, x.Snapshot });
        await foreach (var revision in revisions.AsAsyncEnumerable().WithCancellation(ct))
            if (!books.Contains(revision.BookId) && Books.RevisionHistory.StoredMedia(revision.Snapshot).Contains(id)) books.Add(revision.BookId);
        return new(await db.Spaces.AnyAsync(s => s.Id == actor.Space && s.PhotoId == id, ct), memories, categories, books.ToArray());
    }
    private Task Revoke(CancellationToken ct) => db.RevokeSpacePublications(actor.Space, ct);
    public Task<Receipt> Decide(Guid id, string action, int version, CancellationToken ct) => atomic.Run(() => DecideCore(id, action, version, ct), ct);
    internal async Task<Receipt> DecideCore(Guid id, string action, int version, CancellationToken ct)
    {
        var row = Found(await db.Deletions.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == id && !x.Closed, ct));
        var now = time.GetUtcNow();
        switch (action)
        {
            case "restore":
                Require(row.Kind != "space", "deletion.state", 409);
                row.Restore(version, now);
                if (row.Kind is "memory" or "book") await Journey.Activity.Partner(db, actor, row.Kind, row.Target, now, ct);
                if (row.Kind == "media")
                {
                    var a = await db.Assets.SingleAsync(x => x.SpaceId == actor.Space && x.Id == row.Target, ct);
                    a.Restore(a.Version, now);
                }
                else
                {
                    Recoverable x = row.Kind == "category" ? await db.Categories.SingleAsync(x => x.SpaceId == actor.Space && x.Id == row.Target, ct) :
                        row.Kind == "memory" ? await db.Memories.SingleAsync(x => x.SpaceId == actor.Space && x.Id == row.Target, ct) :
                        await db.Books.SingleAsync(x => x.SpaceId == actor.Space && x.Id == row.Target, ct);
                    if (x is Memory memory)
                    {
                        Require(await db.Memories.AnyAsync(m => m.Id == memory.Id && m.SpaceId == actor.Space &&
                            m.Categories.Any() && m.Categories.All(link => db.Categories.Any(c =>
                                c.SpaceId == actor.Space && c.Id == link.CategoryId && c.Deleted == null)), ct), "categories.invalid", 409);
                        var photos = await db.Memories.Where(m => m.Id == memory.Id && m.SpaceId == actor.Space)
                            .SelectMany(m => m.Photos).Select(p => p.AssetId).ToArrayAsync(ct);
                        Require(photos.Contains(memory.Primary), "primary.invalid", 409);
                        await Assets.RequireReady(db, actor.Space, photos, "photo", ct);
                        await Assets.RequireReady(db, actor.Space, memory.Extras, null, ct);
                    }
                    if (x is Category category) await new Categories(actor, db, atomic)
                        .EnsureUniqueName(category.Id, category.Name, category.Arabic, ct);
                    x.Restore(x.Version, now);
                }
                break;
            case "request":
                Require(await db.Members.CountAsync(x => x.SpaceId == actor.Space, ct) == 2, "partner.required", 409);
                row.Propose(actor.User, version);
                await Journey.Activity.Partner(db, actor, "approval", row.Id, now, ct);
                db.Approvals.Add(new(id, actor.User));
                break;
            case "approve":
                row.Decide(actor.User, true, version);
                db.Approvals.Add(new(id, actor.User));
                if (row.Kind == "space")
                {
                    row.CloseSpaceRequest(true);
                    db.Jobs.Add(new Job
                    {
                        Kind = "erase-space",
                        Target = row.Id,
                        SpaceId = row.SpaceId,
                        UserId = actor.User,
                        Due = now.AddDays(30)
                    });
                    (await db.Spaces.SingleAsync(s => s.Id == actor.Space, ct)).Restrict();
                    await Revoke(ct);
                    break;
                }
                (await db.Jobs.SingleAsync(x => x.Target == id && x.Kind == "purge", ct)).Due = now;
                break;
            case "reject":
                row.Decide(actor.User, false, version);
                if (row.Kind == "space") row.CloseSpaceRequest(false);
                db.Approvals.RemoveRange(await db.Approvals.Where(x => x.RequestId == id).ToListAsync(ct));
                break;
            default: throw new Rule("invalid");
        }
        return new Receipt(row.Id, row.Version);
    }

    public async Task<PrivacyResult> Privacy(Guid id, CancellationToken ct)
    {
        // Only a claimant's disposition survives loss of tenant access. Never return a target or payload.
        var claim = Found(await db.Cases.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.UserId == actor.User, ct));
        var work = await db.Jobs.Where(j => j.OperationId == id && j.Kind == "dispose-object" && j.UserId == actor.User)
            .Select(j => new { j.Done, j.Failed }).ToListAsync(ct);
        var state = work.Count == 0 ? "restricted" : work.Any(j => j.Failed) ? "cleanup-failed" :
            work.All(j => j.Done) ? "withdrawn" : "withdrawing";
        return new(id, claim.At, state);
    }

    public Task<Receipt> Restrict(PrivacyInput input, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(input.Kind is "memory" or "media" or "book" && await Publishing.Publishing.Available(db, actor.Space, input.Kind, input.Target, ct), "missing", 404);
        var item = new PrivacyCase { UserId = actor.User, SpaceId = actor.Space, Kind = input.Kind, Target = input.Target, At = time.GetUtcNow() };
        if (input.WithdrawUploadVersion is int version)
        {
            Require(input.Kind == "media");
            var asset = Found(await db.Assets.SingleOrDefaultAsync(a => a.Id == input.Target && a.SpaceId == actor.Space &&
                a.UserId == actor.User && a.Scope == "shared", ct));
            var parts = await db.Chunks.Where(c => c.AssetId == asset.Id).ToListAsync(ct);
            var objects = parts.Select(c => c.Key).Append(asset.Id).ToHashSet();
            if (asset.PreviewKey is Guid key) objects.Add(key);
            asset.Withdraw(actor.User, version, item.At);
            db.Chunks.RemoveRange(parts);
            foreach (var id in objects)
                db.Jobs.Add(new Job
                {
                    UserId = actor.User,
                    SpaceId = actor.Space,
                    OperationId = item.Id,
                    Kind = "dispose-object",
                    Target = id,
                    Due = item.At
                });
        }
        db.Cases.Add(item);
        var space = await db.Spaces.SingleAsync(x => x.Id == actor.Space, ct);
        space.Restrict();
        await Revoke(ct);
        return new Receipt(item.Id);
    }, ct);
}
