namespace OurChapter.Application.Library;

public interface IObjects
{
    Task<(Guid Key, string Hash)> WriteChunk(Stream stream, int length, CancellationToken ct);
    Stream Read(Guid key, string variant);
    void Remove(Guid key, string variant);
}
public sealed record Upload(string Scope, string Mime, long Size);
public sealed record UploadState(Guid Id, long Received, long Size, string State, int Version);
public sealed record AssetInfo(Guid Id, string Scope, string Mime, string Kind, long Size, int Width, int Height, int Version);
public sealed class StorageLimits
{
    public long MaxBytes { get; init; } = 100_000_000;
    public int ChunkBytes { get; init; } = 4_194_304;
    public int Batch { get; init; } = 30;
}
public sealed class Assets(IStore db, Actor actor, IObjects storage, StorageLimits limits, TimeProvider time) : ISlice
{
    public static async Task RequireReady(IStore db, Guid space, IEnumerable<Guid> values, string? kind, CancellationToken ct)
    {
        var ids = values.Distinct().ToArray();
        if (ids.Length == 0) return;
        var count = await db.Assets.CountAsync(x => x.SpaceId == space && x.Scope == "shared" && x.State == "ready" && x.Deleted == null &&
            (kind == null || x.Kind == kind) && ids.Contains(x.Id), ct);
        Require(count == ids.Length, "media.unavailable", 404);
    }
    public async Task<List<UploadState>> Start(Upload[] items, CancellationToken ct)
    {
        Require(items.Length > 0 && items.Length <= limits.Batch);
        var list = new List<UploadState>();
        foreach (var item in items)
        {
            Require(item.Size <= limits.MaxBytes, "media.limit", 413);
            var asset = Asset.Start(actor.User, actor.Tenant, item.Scope, item.Mime, item.Size, time.GetUtcNow());
            db.Assets.Add(asset);
            list.Add(State(asset));
        }
        await db.SaveChangesAsync(ct);
        return list;
    }
    private static UploadState State(Asset x) => new(x.Id, x.Received, x.Size, x.State, x.Version);
    private async Task<Asset> Owned(Guid id, CancellationToken ct) => Found(await db.Assets.SingleOrDefaultAsync(x =>
        x.Id == id && x.UserId == actor.User && x.CapsuleId == null && x.Deleted == null, ct));
    public async Task<UploadState> Status(Guid id, CancellationToken ct) => State(await Owned(id, ct));
    public async Task<UploadState> Append(Guid id, long offset, long? length, Stream body, CancellationToken ct)
    {
        Require(length is > 0 && length <= limits.ChunkBytes, "chunk.size", 413);
        var asset = await Owned(id, ct);
        Require(offset >= 0 && offset <= asset.Received, "upload.offset", 409);
        var (key, hash) = await storage.WriteChunk(body, (int)length!.Value, ct);
        var saved = false;
        try
        {
            if (offset < asset.Received)
            {
                Require(await db.Chunks.AnyAsync(x => x.AssetId == id && x.Offset == offset && x.Hash == hash, ct), "upload.offset", 409);
                return State(asset);
            }
            asset.Append(offset, (int)length.Value);
            db.Chunks.Add(new Chunk { AssetId = id, Offset = offset, Key = key, Hash = hash, Size = (int)length.Value });
            if (asset.State == "processing")
                db.Jobs.Add(new Job { Kind = "media", SpaceId = asset.SpaceId, UserId = actor.User, Target = id, Due = time.GetUtcNow() });
            await db.SaveChangesAsync(ct);
            saved = true;
            return State(asset);
        }
        finally { if (!saved) storage.Remove(key, "part"); }
    }
    public Task<List<AssetInfo>> List(int offset, CancellationToken ct) => db.Assets.AsNoTracking()
        .Where(x => x.Scope != "capsule" && x.Deleted == null && x.State == "ready" &&
            (x.SpaceId == actor.Tenant && x.SpaceId != null || x.SpaceId == null && x.UserId == actor.User))
        .OrderByDescending(x => x.Created).ThenBy(x => x.Id).Skip(Math.Max(0, offset)).Take(50)
        .Select(x => new AssetInfo(x.Id, x.Scope, x.Mime, x.Kind, x.Size, x.Width, x.Height, x.Version)).ToListAsync(ct);
    public async Task<Download> Read(Guid id, bool preview, bool original, CancellationToken ct)
    {
        var asset = Found(await db.Assets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Scope != "capsule" &&
            x.Deleted == null && x.State == "ready" && (x.SpaceId == actor.Tenant && x.SpaceId != null || x.SpaceId == null && x.UserId == actor.User), ct));
        Require(!preview || asset.Kind != "attachment");
        var audio = asset.Kind == "audio";
        return new(storage.Read(id, preview ? (audio ? "sample" : "thumb") : "original"), preview ? (audio ? "audio/mpeg" : "image/jpeg") : asset.Mime,
            original || asset.Kind == "attachment" ? id.ToString() : null);
    }
}
