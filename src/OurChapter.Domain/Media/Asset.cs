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
    public bool Voice { get; private set; }
    public double? Seconds { get; private set; }
    public DateTimeOffset? Captured { get; private set; }
    public string? Digest { get; private set; }
    public Guid? PreviewKey { get; private set; }
    public void ReplacePreviews(int version, Guid key)
    {
        Rule.Require(State == "ready" && Kind == "photo" && Deleted == null && key != Guid.Empty);
        Advance(version);
        PreviewKey = key;
    }
    public long? ImageHash { get; private set; }
    public int? HashVersion { get; private set; }
    public string? Metadata { get; private set; }
    public DateOnly? FilenameDate { get; private set; }
    public void Suggest(DateOnly? date) => FilenameDate = date;
    public void Describe(MediaDetails details, long? hash)
    {
        Rule.Require(details.Latitude is null or >= -90 and <= 90 && details.Longitude is null or >= -180 and <= 180);
        ImageHash = hash;
        HashVersion = hash.HasValue ? 1 : null;
        Metadata = System.Text.Json.JsonSerializer.Serialize(details);
    }
    public Guid? DuplicateOf { get; private set; }
    public DateTimeOffset? LastActivity { get; private set; }
    public Guid? CapsuleId { get; private set; }
    public static Asset Start(Guid owner, Guid? space, string scope, string mime, long size, DateTimeOffset now, bool voice = false)
    {
        Rule.Require(size > 0 && (scope is "personal" or "staged" or "capsule" || scope == "shared" && space != null));
        var kind = mime switch
        {
            "image/jpeg" or "image/png" or "image/webp" or "image/heic" => "photo",
            "video/mp4" or "video/quicktime" or "video/webm" => "video",
            "audio/mpeg" or "audio/wav" or "audio/ogg" or "audio/mp4" or "audio/aac" => "audio",
            "text/plain" or "application/vnd.openxmlformats-officedocument.wordprocessingml.document" or "application/pdf" => "attachment",
            _ => throw new Rule("media.unsupported")
        };
        Rule.Require(!voice || kind == "audio", "media.unsupported");
        return new Asset { Voice = voice, UserId = owner, SpaceId = scope == "shared" ? space : null, Scope = scope, Mime = mime, Kind = kind, Size = size, Created = now };
    }
    public void Append(long offset, int count, DateTimeOffset? at = null)
    {
        Rule.Require(State == "uploading" && Received == offset && count > 0 && count <= Size - Received, "upload.offset", 409);
        LastActivity = at; Received += count; Version++;
        if (Received == Size) State = "processing";
    }
    public void Reuse(Guid original)
    {
        Rule.Require(Scope == "shared" && State == "processing" && original != Id);
        DuplicateOf = original; State = "duplicate"; Version++;
    }
    public void Cancel()
    {
        Rule.Require(State == "uploading", "upload.offset", 409);
        State = "cancelled"; Version++;
    }
    public void Process(int width, int height, string? digest = null, double? seconds = null, DateTimeOffset? captured = null)
    {
        Rule.Require(State == "processing" && (Kind != "photo" || width > 0 && height > 0));
        Digest = digest; Seconds = seconds; Captured = captured;
        State = "ready"; Width = width; Height = height; Version++;
    }
    public void Share(Guid user, Guid tenant)
    {
        Rule.Require(user == UserId && State == "ready" && Deleted == null && Scope == "staged", "media.scope", 403);
        Scope = "shared"; SpaceId = tenant; Version++;
    }
    public void Release(Guid user, Guid capsule)
    {
        Rule.Require(user == UserId && Scope == "capsule" && CapsuleId == capsule);
        CapsuleId = null; Version++;
    }
    public void Enclose(Guid user, Guid capsule)
    {
        Rule.Require(user == UserId && Scope == "capsule" && CapsuleId == null && State == "ready" && Deleted == null, "media.scope", 403);
        CapsuleId = capsule; Version++;
    }
    public void Withdraw(Guid user, int version, DateTimeOffset now)
    {
        Rule.Require(UserId == user && Scope == "shared" && CapsuleId == null, "media.scope", 403);
        Delete(version, now);
        State = "withdrawn";
        PreviewKey = null;
        Digest = Metadata = null;
        Captured = LastActivity = null;
        Seconds = null;
        ImageHash = HashVersion = null;
        FilenameDate = null;
        Width = Height = 0;
        Size = Received = 0;
    }
    public void Delete(int version, DateTimeOffset now)
    {
        Rule.Require(State == "ready" && Deleted == null);
        Advance(version); Deleted = now;
    }
    public void Restore(int version, DateTimeOffset now)
    {
        Rule.Require(State == "ready" && Deleted > now.AddDays(-30));
        Advance(version); Deleted = null;
    }
}
public sealed record MediaDetails(DateTimeOffset Extracted, DateTime? LocalCapture = null, string? Offset = null,
    int? Orientation = null, double? Latitude = null, double? Longitude = null, string? VideoCodec = null,
    string? AudioCodec = null, int? SampleRate = null, int? Channels = null, long? BitRate = null, double? FrameRate = null, int Version = 1);

public sealed class Chunk
{
    public Guid AssetId { get; init; }
    public long Offset { get; init; }
    public Guid Key { get; init; }
    public int Size { get; init; }
    public required string Hash { get; init; }
}
