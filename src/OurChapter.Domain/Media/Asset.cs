namespace OurChapter.Domain;

public sealed class Asset : Versioned
{
    private Asset() { }
    public Guid UserId { get; private set; }
    public Guid? SpaceId { get; private set; }
    public string Scope { get; private set; } = "";
    public string Mime { get; private set; } = "";
    public string Kind { get; private set; } = "";
    public long Size { get; private set; }
    public long Received { get; private set; }
    public string State { get; private set; } = "uploading";
    public DateTimeOffset Created { get; private set; }
    public DateTimeOffset? Deleted { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public Guid? CapsuleId { get; private set; }
    public static Asset Start(Guid owner, Guid? space, string scope, string mime, long size, DateTimeOffset now)
    {
        Rule.Require(size > 0 && (scope is "personal" or "staged" or "capsule" || scope == "shared" && space != null));
        var kind = mime switch
        {
            "image/jpeg" or "image/png" or "image/webp" or "image/heic" => "photo",
            "video/mp4" or "video/webm" => "video",
            "audio/mpeg" or "audio/wav" or "audio/ogg" => "audio",
            "application/pdf" => "attachment",
            _ => throw new Rule("media.unsupported")
        };
        return new Asset { UserId = owner, SpaceId = scope == "shared" ? space : null, Scope = scope, Mime = mime, Kind = kind, Size = size, Created = now };
    }
    public void Append(long offset, int count)
    {
        Rule.Require(State == "uploading" && Received == offset && count > 0 && count <= Size - Received, "upload.offset", 409);
        Received += count; Version++;
        if (Received == Size) State = "processing";
    }
    public void Process(int width, int height)
    {
        Rule.Require(State == "processing" && (Kind != "photo" || width > 0 && height > 0));
        State = "ready"; Width = width; Height = height; Version++;
    }
    public void Share(Guid user, Guid tenant)
    {
        Rule.Require(user == UserId && State == "ready" && Deleted == null && Scope == "staged", "media.scope", 403);
        Scope = "shared"; SpaceId = tenant; Version++;
    }
    public void Enclose(Guid user, Guid capsule)
    {
        Rule.Require(user == UserId && Scope == "capsule" && CapsuleId == null && State == "ready" && Deleted == null, "media.scope", 403);
        CapsuleId = capsule; Version++;
    }
    public void Delete(int version, DateTimeOffset now)
    {
        Rule.Require(State == "ready" && Deleted == null);
        Advance(version); Deleted = now;
    }
    public void Restore(int version, DateTimeOffset now)
    {
        Rule.Require(Deleted > now.AddDays(-30));
        Advance(version); Deleted = null;
    }
}
public sealed class Chunk
{
    public Guid AssetId { get; init; }
    public long Offset { get; init; }
    public Guid Key { get; init; }
    public int Size { get; init; }
    public required string Hash { get; init; }
}
