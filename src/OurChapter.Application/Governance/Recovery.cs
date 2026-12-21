using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
namespace OurChapter.Application.Governance;

public sealed record RemovalInput(string Kind, Guid Target, int Version);
public sealed record DeletedItem(Guid Id, Guid Target, string Kind, string State, DateTimeOffset Due, int Version);
public sealed record PrivacyInput(string Kind, Guid Target);
public sealed class Recovery(IStore db, Actor actor, IAtomic atomic, TimeProvider time) : ISlice
{
    public Task<List<DeletedItem>> Deleted(int offset, CancellationToken ct) => db.Deletions.Where(x => x.SpaceId == actor.Space && !x.Closed)
        .OrderBy(x => x.Due).Skip(Math.Max(offset, 0)).Take(50).Select(x => new DeletedItem(x.Id, x.Target, x.Kind, x.State, x.Due, x.Version)).ToListAsync(ct);

    public Task<Receipt> Delete(RemovalInput data, CancellationToken ct) => atomic.Run(async () =>
    {
        var now = time.GetUtcNow();
        switch (data.Kind)
        {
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
        var request = Deletion.Start(actor.Space, data.Target, actor.User, data.Kind, now);
        db.Deletions.Add(request);
        db.Jobs.Add(new Job { Target = request.Id, Kind = "purge", UserId = actor.User, SpaceId = actor.Space, Due = request.Due });
        await Revoke(ct);
        return new Receipt(request.Id);
    }, ct);
    public static async Task Independent(IStore db, Guid space, Guid id, CancellationToken ct)
    {
        Require(!await db.Spaces.AnyAsync(x => x.Id == space && x.PhotoId == id, ct) &&
            !await db.Categories.AnyAsync(x => x.SpaceId == space && x.Image == id, ct) &&
            !await db.Memories.AnyAsync(x => x.SpaceId == space && (x.Photos.Any(p => p.AssetId == id) || x.Extras.Contains(id)), ct), "dependency", 409);
        await foreach (var json in db.Revisions.Where(x => x.SpaceId == space).Select(x => x.Snapshot).AsAsyncEnumerable().WithCancellation(ct))
            Require(!Design.Parse(json).MediaIds().Contains(id), "dependency", 409);
    }
    private async Task Revoke(CancellationToken ct)
    {
        foreach (var item in await db.Publications.Where(x => x.SpaceId == actor.Space && x.State != "revoked").ToListAsync(ct)) item.Revoke();
    }
    public Task<Receipt> Decide(Guid id, string action, int version, CancellationToken ct) => atomic.Run(async () =>
    {
        var row = Found(await db.Deletions.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == id && !x.Closed, ct));
        var now = time.GetUtcNow();
        switch (action)
        {
            case "restore":
                row.Restore(version, now);
                if (row.Kind == "media")
                {
                    var a = await db.Assets.SingleAsync(x => x.SpaceId == actor.Space && x.Id == row.Target, ct);
                    a.Restore(a.Version, now);
                }
                else
                {
                    Recoverable x = row.Kind == "memory" ? await db.Memories.SingleAsync(x => x.SpaceId == actor.Space && x.Id == row.Target, ct) :
                        await db.Books.SingleAsync(x => x.SpaceId == actor.Space && x.Id == row.Target, ct);
                    x.Restore(x.Version, now);
                }
                break;
            case "request":
                Require(await db.Members.CountAsync(x => x.SpaceId == actor.Space, ct) == 2, "partner.required", 409);
                row.Propose(actor.User, version);
                db.Approvals.Add(new(id, actor.User));
                break;
            case "approve":
                row.Decide(actor.User, true, version);
                db.Approvals.Add(new(id, actor.User));
                (await db.Jobs.SingleAsync(x => x.Target == id && x.Kind == "purge", ct)).Due = now;
                break;
            case "reject":
                row.Decide(actor.User, false, version);
                db.Approvals.RemoveRange(await db.Approvals.Where(x => x.RequestId == id).ToListAsync(ct));
                break;
            default: throw new Rule("invalid");
        }
        return new Receipt(row.Id, row.Version);
    }, ct);

    public Task<Receipt> Restrict(PrivacyInput input, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(input.Kind is "memory" or "media" or "book" && await Publishing.Publishing.Available(db, actor.Space, input.Kind, input.Target, ct), "missing", 404);
        var item = new PrivacyCase { UserId = actor.User, SpaceId = actor.Space, Kind = input.Kind, Target = input.Target, At = time.GetUtcNow() };
        db.Cases.Add(item);
        var space = await db.Spaces.SingleAsync(x => x.Id == actor.Space, ct);
        space.Restrict();
        await Revoke(ct);
        return new Receipt(item.Id);
    }, ct);
}
