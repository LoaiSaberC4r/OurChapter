using OurChapter.Application.Governance;
using OurChapter.Application.Library;
namespace OurChapter.Infrastructure.Governance;

public sealed class Purge(OurChapterDbContext db, Actor actor, TimeProvider time, IObjects files) : IJobHandler
{
    public string Kind => "purge";
    public async Task Run(Job job, CancellationToken ct)
    {
        Require(!await db.Jobs.AnyAsync(j => j.Kind == "backup" && j.Lease != null && !j.Done, ct), "backup.active", 409);
        var space = Found(await db.Spaces.SingleOrDefaultAsync(x => x.Id == job.SpaceId && !x.Restricted && db.Members.Any(m => m.UserId == job.UserId && m.SpaceId == x.Id && db.Users.Any(u => u.Id == m.UserId && !u.Suspended && !u.ErasureRequested)), ct));
        actor.Bind(job.UserId, Guid.Empty, space.Id, "", "en", "UTC");
        var deletion = Found(await db.Deletions.SingleOrDefaultAsync(x => x.SpaceId == space.Id && x.Id == job.Target && x.Requester == job.UserId, ct));
        if (deletion.Closed) return;
        if (deletion.Due > time.GetUtcNow())
            Require(await db.Approvals.CountAsync(x => x.RequestId == deletion.Id && db.Members.Any(m => m.SpaceId == space.Id && m.UserId == x.UserId), ct) == 2);
        var id = deletion.Target;
        Require(!await db.Capsules.AnyAsync(x => x.SpaceId == space.Id && x.Contents.Contains(id.ToString()), ct), "dependency", 409);
        deletion.Purge(time.GetUtcNow());
        if (deletion.Kind == "media")
        {
            await Recovery.Independent(db, space.Id, id, ct);
            foreach (var category in await db.Categories.Where(x => x.SpaceId == space.Id && x.Image == id).ToListAsync(ct))
                category.RemoveImage();
            var item = await db.Assets.SingleAsync(x => x.SpaceId == space.Id && x.Id == id && x.Deleted != null, ct);
            var parts = await db.Chunks.Where(x => x.AssetId == id).ToListAsync(ct);
            foreach (var part in parts) files.Remove(part.Key, "part");
            db.Chunks.RemoveRange(parts);
            if (item.PreviewKey.HasValue)
                db.Jobs.Add(new Job
                {
                    Kind = "retire-previews",
                    Target = item.PreviewKey.Value,
                    UserId = job.UserId,
                    SpaceId = job.SpaceId,
                    Due = time.GetUtcNow()
                });
            db.Assets.Remove(item);
            db.Jobs.Add(new Job { Kind = "erase", Target = id, UserId = job.UserId, SpaceId = space.Id, Due = time.GetUtcNow() });
        }
        else if (deletion.Kind == "category")
            db.Remove(await db.Categories.SingleAsync(x => x.SpaceId == space.Id && x.Id == id && x.Deleted != null, ct));
        else if (deletion.Kind == "memory")
        {
            var memory = await db.Memories.Include(x => x.Categories).Include(x => x.Photos).SingleAsync(x => x.Id == id && x.SpaceId == space.Id && x.Deleted != null, ct);
            await db.MemoryTags.Where(t => t.SpaceId == space.Id && t.MemoryId == id).ExecuteDeleteAsync(ct);
            db.RemoveRange(memory.Categories); db.RemoveRange(memory.Photos); db.Remove(memory);
        }
        else
        {
            await db.ReadingRooms.Where(x => x.SpaceId == space.Id && x.BookId == id).ExecuteDeleteAsync(ct);
            await db.Bookmarks.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space.Id && x.BookId == id).ExecuteDeleteAsync(ct);
            await db.BookElementKeys.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space.Id && x.BookId == id).ExecuteDeleteAsync(ct);
            await db.BookPages.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == space.Id && x.BookId == id).ExecuteDeleteAsync(ct);
            db.RemoveRange(await db.Revisions.Where(x => x.SpaceId == space.Id && x.BookId == id).ToListAsync(ct));
            db.Remove(await db.Books.SingleAsync(x => x.SpaceId == space.Id && x.Id == id && x.Deleted != null, ct));
        }
        db.RemoveRange(await db.Interactions.Where(x => x.SpaceId == space.Id && x.Target == id).ToListAsync(ct));
        foreach (var qr in await db.Qr.Where(x => x.SpaceId == space.Id && x.Target == id).ToListAsync(ct)) qr.Revoke();
    }
}
public sealed class Erase(OurChapterDbContext db, IObjects files) : IJobHandler
{
    public string Kind => "erase";
    public async Task Run(Job job, CancellationToken ct)
    {
        Require(!await db.Jobs.AnyAsync(j => j.Kind == "backup" && j.Lease != null && !j.Done, ct), "backup.active", 409);
        if (await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.Id == job.Target, ct) ||
           !await db.Deletions.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.SpaceId == job.SpaceId && x.Target == job.Target && x.State == "purged" && x.Kind == "media", ct)) return;
        await db.Artifacts.Where(x => x.Target == job.Target).ExecuteDeleteAsync(ct);
        foreach (var variant in new[] { "original", "sample", "thumb", "play", "print", "small", "preview" }) files.Remove(job.Target, variant);
    }
}
