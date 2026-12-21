using OurChapter.Application.Library;
namespace OurChapter.Application.Journey;

public sealed record DraftCapsule(string Title, string? Description, Guid Recipient, DateTimeOffset Opens, Payload Content);
public sealed record CapsuleView(Guid Id, string Title, string? Description, Guid Recipient, DateTimeOffset Opens, bool Sealed, int Version);
public sealed class Capsules(IStore db, Actor actor, TimeProvider time, IObjects storage) : ISlice
{
    public async Task<Receipt> Draft(DraftCapsule data, CancellationToken ct)
    {
        Require(await db.Members.AnyAsync(x => x.SpaceId == actor.Space && x.UserId == data.Recipient, ct), "recipient.invalid");
        var content = Found(data.Content);
        var item = Capsule.Draft(actor.Space, actor.User, data.Recipient, data.Title, data.Description, data.Opens, content);
        Require(await db.Memories.CountAsync(x => x.SpaceId == actor.Space && x.Deleted == null && content.Memories.Contains(x.Id), ct) == content.Memories.Length);
        Require(await db.Books.CountAsync(x => x.SpaceId == actor.Space && x.Deleted == null && content.Books.Contains(x.Id), ct) == content.Books.Length);
        var assets = await db.Assets.Where(x => x.UserId == actor.User && x.Scope == "capsule" && (x.Kind == "video" || x.Kind == "audio") && content.Media.Contains(x.Id)).ToListAsync(ct);
        Require(assets.Count == content.Media.Length);
        foreach (var asset in assets) asset.Enclose(actor.User, item.Id);
        db.Capsules.Add(item);
        await db.SaveChangesAsync(ct);
        return new(item.Id);
    }
    public Task<List<CapsuleView>> List(CancellationToken ct) => db.Capsules.Where(x => x.SpaceId == actor.Space && (x.Author == actor.User || x.Sealed && x.Recipient == actor.User))
        .OrderBy(x => x.Opens).Take(100).Select(x => new CapsuleView(x.Id, x.Title, x.Description, x.Recipient, x.Opens, x.Sealed, x.Version)).ToListAsync(ct);
    public async Task Seal(Guid id, int version, CancellationToken ct)
    {
        var item = Found(await db.Capsules.SingleOrDefaultAsync(x => x.Id == id && x.SpaceId == actor.Space && x.Author == actor.User, ct));
        item.Seal(actor.User, version, time.GetUtcNow());
        db.Jobs.Add(new Job { Target = id, Kind = "capsule", UserId = item.Recipient, SpaceId = actor.Space, Due = item.Opens });
        await db.SaveChangesAsync(ct);
    }
    private async Task<Capsule> Load(Guid id, CancellationToken ct) => Found(await db.Capsules.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == id, ct));
    public async Task<Payload> Open(Guid id, CancellationToken ct) => (await Load(id, ct)).Open(actor.User, time.GetUtcNow());
    public async Task<Download> Read(Guid id, Guid file, CancellationToken ct)
    {
        var item = await Load(id, ct);
        Require(item.Open(actor.User, time.GetUtcNow()).Media.Contains(file), "missing", 404);
        var mime = Found(await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.Id == file && x.UserId == item.Author && x.Scope == "capsule" &&
            x.CapsuleId == id && x.State == "ready" && x.Deleted == null).Select(x => x.Mime).SingleOrDefaultAsync(ct));
        return new(storage.Read(file, "original"), mime);
    }
}
