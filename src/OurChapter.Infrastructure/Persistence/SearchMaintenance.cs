namespace OurChapter.Infrastructure.Persistence;

// Reconcile persisted search keys without materializing private content in a maintenance process.
// ExecuteUpdate reads current columns in the same statement. No detached document can win a race.
internal sealed class SearchMaintenance(OurChapterDbContext db, Access access, TimeProvider time) : IJobHandler
{
    public string Kind => "search-rebuild";

    private async Task Validate(Job job, CancellationToken ct)
    {
        Require(job.SessionId.HasValue && await access.Bind(job.UserId, job.SessionId.Value, ct) &&
            await db.UserClaims.AnyAsync(c => c.UserId == job.UserId && c.ClaimType == "permission" && c.ClaimValue == "search.manage", ct), "denied", 403);
        Require(await db.Jobs.AnyAsync(j => j.Id == job.Id && j.Lease == job.Lease && !j.CancelRequested &&
            !j.Done && j.Due > time.GetUtcNow(), ct), "job.stopped", 409);
    }

    public async Task Run(Job job, CancellationToken ct)
    {
        // Maintenance reads only keys for the explicitly granted space. Recompute derived
        // columns in batches. Deleted rows remain excluded by all search readers.
        var space = job.SpaceId!.Value;
        var active = db.Spaces.Where(s => s.Id == space && !s.Restricted);
        var memories = db.Memories.IgnoreQueryFilters(["ActorVisibility"]).Where(m =>
            m.SpaceId == space && m.Deleted == null && active.Any());
        var categories = db.Categories.IgnoreQueryFilters(["ActorVisibility"]).Where(c =>
            c.SpaceId == space && c.Deleted == null && active.Any());
        Guid? after = null;
        while (true)
        {
            await Validate(job, ct);
            var ids = await memories.Where(m => after == null || m.Id.CompareTo(after.Value) > 0)
                .OrderBy(m => m.Id).Select(m => m.Id).Take(100).ToArrayAsync(ct);
            if (ids.Length == 0) break;
            var batch = memories.Where(m => ids.Contains(m.Id));
            await batch.ExecuteUpdateAsync(q => q.SetProperty(m => m.Title, m => m.Title)
                .SetProperty(m => m.Location, m => m.Location).SetProperty(m => m.Description, m => m.Description), ct);
            Require(!await batch.AnyAsync(m => EF.Property<string>(m, "TitleKey") != SearchText.Key(m.Title) ||
                EF.Property<string>(m, "LocationKey") != SearchText.Key(m.Location ?? "") ||
                EF.Property<string>(m, "BodyKey") != SearchText.Key(m.Description ?? ""), ct), "search.index", 409);
            after = ids[^1];
        }
        after = null;
        while (true)
        {
            await Validate(job, ct);
            var ids = await categories.Where(c => after == null || c.Id.CompareTo(after.Value) > 0)
                .OrderBy(c => c.Id).Select(c => c.Id).Take(100).ToArrayAsync(ct);
            if (ids.Length == 0) break;
            var batch = categories.Where(c => ids.Contains(c.Id));
            await batch.ExecuteUpdateAsync(q => q.SetProperty(c => c.Name, c => c.Name).SetProperty(c => c.Arabic, c => c.Arabic), ct);
            Require(!await batch.AnyAsync(c => EF.Property<string>(c, "NameKey") != SearchText.Key(c.Name + " " + (c.Arabic ?? "")), ct), "search.index", 409);
            after = ids[^1];
        }
        // The same grant authorizes only an in-place refresh for this active
        // tenant. The trigger reads the locked current row, never a saved copy.
        var books = db.Books.IgnoreQueryFilters(["ActorVisibility"]).Where(b =>
            b.SpaceId == space && b.Deleted == null && active.Any());
        after = null;
        while (true)
        {
            await Validate(job, ct);
            var batch = await books.Where(b => after == null || b.Id.CompareTo(after.Value) > 0)
                .OrderBy(b => b.Id).Select(b => new { b.Id, b.StorageVersion }).Take(8).ToArrayAsync(ct);
            if (batch.Length == 0) break;
            var ids = batch.Select(b => b.Id).ToArray();
            await books.Where(b => ids.Contains(b.Id)).ExecuteUpdateAsync(q =>
                q.SetProperty(b => b.Snapshot, b => b.Snapshot).SetProperty(b => b.Title, b => b.Title), ct);
            var pagedIds = batch.Where(b => b.StorageVersion == 1).Select(b => b.Id).ToArray();
            if (pagedIds.Length > 0)
            {
                await db.BookPages.IgnoreQueryFilters(["ActorVisibility"])
                    .Where(p => p.SpaceId == space && pagedIds.Contains(p.BookId))
                    .ExecuteUpdateAsync(q => q.SetProperty(p => p.CanvasJson, p => p.CanvasJson), ct);
            }
            after = batch[^1].Id;
        }
        Require(await active.AnyAsync(ct), "missing", 404);
        db.Audits.Add(new Audit { UserId = job.UserId, Target = job.Id, Action = "admin.search.rebuilt", At = time.GetUtcNow() });
    }
}
