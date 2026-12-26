using OurChapter.Application.Library;
namespace OurChapter.Application.Journey;

public sealed record DraftCapsule(string Title, string? Description, Guid Recipient, DateTimeOffset Opens, Payload Content, bool Both = false, int Version = 0);
public sealed record CapsuleView(Guid Id, string Title, string? Description, Guid Recipient, DateTimeOffset Opens, bool Sealed, int Version, bool Both, Guid Author, bool Available);
public sealed class Capsules(IStore db, Actor actor, TimeProvider time, IObjects storage, IAtomic atomic) : ISlice
{
    public Task<Receipt> Draft(DraftCapsule data, CancellationToken ct, Guid? id = null) => atomic.Run(async () =>
    {
        Require(data.Opens > time.GetUtcNow(), "date.future");
        Require(data.Recipient != actor.User, "recipient.invalid");
        Require(await db.Members.AnyAsync(x => x.SpaceId == actor.Space && x.UserId == data.Recipient, ct), "recipient.invalid");
        var content = Found(data.Content);
        var draft = Capsule.Draft(actor.Space, actor.User, data.Recipient, data.Title, data.Description, data.Opens, content, data.Both);
        var item = id.HasValue ? await Load(id.Value, ct) : draft;
        if (id.HasValue) item.Revise(actor.User, data.Version, draft, time.GetUtcNow());
        else db.Capsules.Add(item);
        Require(await db.Memories.CountAsync(x => x.SpaceId == actor.Space && x.Deleted == null && content.Memories.Contains(x.Id), ct) == content.Memories.Length);
        Require(await db.Books.CountAsync(x => x.SpaceId == actor.Space && x.Deleted == null && content.Books.Contains(x.Id), ct) == content.Books.Length);
        var files = content.Image is Guid image ? content.Media.Append(image).ToArray() : content.Media;
        var assets = await db.Assets.Where(x => x.UserId == actor.User && x.Scope == "capsule" &&
            (files.Contains(x.Id) || x.CapsuleId == item.Id)).ToListAsync(ct);
        Require(assets.Count(a => files.Contains(a.Id)) == files.Length);
        foreach (var asset in assets)
        {
            if (!files.Contains(asset.Id)) { asset.Release(actor.User, item.Id); continue; }
            Require(asset.Id == content.Image ? asset.Kind == "photo" : asset.Kind is "video" or "audio");
            if (asset.CapsuleId != item.Id) asset.Enclose(actor.User, item.Id);
        }
        return new Receipt(item.Id, item.Version);
    }, ct);
    public Task<List<CapsuleView>> List(CancellationToken ct, int offset = 0) => db.Capsules.Where(x => x.SpaceId == actor.Space && (x.Author == actor.User || x.Sealed && x.Recipient == actor.User))
        .OrderBy(x => x.Opens).ThenBy(x => x.Id).Skip(Math.Max(0, offset)).Take(100).Select(x => new CapsuleView(x.Id, x.Title, x.Description, x.Recipient, x.Opens, x.Sealed, x.Version, x.Both, x.Author,
            x.Sealed && x.Opens <= time.GetUtcNow() && (x.Both || x.Recipient == actor.User))).ToListAsync(ct);
    public Task Seal(Guid id, int version, CancellationToken ct) => atomic.Run(async () =>
    {
        var item = Found(await db.Capsules.SingleOrDefaultAsync(x => x.Id == id && x.SpaceId == actor.Space && x.Author == actor.User, ct));
        item.Seal(actor.User, version, time.GetUtcNow());
        db.Jobs.Add(new Job { Target = id, Kind = "capsule", UserId = item.Recipient, SpaceId = actor.Space, Due = item.Opens });
        if (item.Both) db.Jobs.Add(new Job { Target = id, Kind = "capsule-author", UserId = item.Author, SpaceId = actor.Space, Due = item.Opens });
        return true;
    }, ct);
    private async Task<Capsule> Load(Guid id, CancellationToken ct) => Found(await db.Capsules.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == id, ct));
    public async Task<Payload> Open(Guid id, CancellationToken ct) => (await Load(id, ct)).Open(actor.User, time.GetUtcNow());
    public async Task<Download> Read(Guid id, Guid file, CancellationToken ct)
    {
        var item = await Load(id, ct);
        var content = item.Open(actor.User, time.GetUtcNow());
        Require(content.Media.Contains(file) || content.Image == file, "missing", 404);
        var mime = Found(await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.Id == file && x.UserId == item.Author && x.Scope == "capsule" &&
            x.CapsuleId == id && x.State == "ready" && x.Deleted == null).Select(x => x.Mime).SingleOrDefaultAsync(ct));
        return new(storage.Read(file, "original"), mime, Eligible: token => db.Capsules.AsNoTracking().AnyAsync(c =>
            c.Id == id && c.SpaceId == actor.Space && c.Version == item.Version, token));
    }
}
