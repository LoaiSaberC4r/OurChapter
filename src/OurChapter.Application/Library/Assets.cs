namespace OurChapter.Application.Library;

public interface IObjects
{
    Task<(Guid Key, string Hash)> WriteChunk(Stream stream, int length, CancellationToken ct);
    Stream Read(Guid key, string variant);
    void Remove(Guid key, string variant);
}
public interface IStorageCapacity
{
    Task EnsureAvailable(long additionalBytes, CancellationToken ct);
}
public sealed record Upload(string Scope, string Mime, long Size, bool Voice = false, string? Filename = null);
public sealed record UploadState(Guid Id, long Received, long Size, string State, int Version, Guid? DuplicateOf = null);
public sealed record AssetInfo(Guid Id, string Scope, string Mime, string Kind, long Size, int Width, int Height, int Version, double? Seconds = null, bool Voice = false, DateTimeOffset? Captured = null, DateTimeOffset? Created = null);
public sealed class StorageLimits
{
    public int Small { get; init; } = 160;
    public int Thumbnail { get; init; } = 480;
    public int Preview { get; init; } = 1280;
    public int GroupMinutes { get; init; } = 180;
    public int GroupMeters { get; init; } = 1000;
    public int TitleWeight { get; init; } = 30;
    public int PhotoWeight { get; init; } = 40;
    public int LocationWeight { get; init; } = 10;
    public int DateWeight { get; init; } = 20;
    public long MaxBytes { get; init; } = long.MaxValue;
    public long PhotoBytes { get; init; } = 25_000_000;
    public long VideoBytes { get; init; } = 500_000_000;
    public long AudioBytes { get; init; } = 100_000_000;
    public long AttachmentBytes { get; init; } = 50_000_000;
    public int VoiceSeconds { get; init; } = 1800;
    public int IdleHours { get; init; } = 48;
    public long QuotaBytes { get; init; } = 0;
    public long ReserveFreeBytes { get; init; } = 0;
    public long Limit(string kind) => Math.Min(MaxBytes, kind switch
    {
        "photo" => PhotoBytes,
        "video" => VideoBytes,
        "audio" => AudioBytes,
        "attachment" => AttachmentBytes,
        _ => throw new Rule("media.unsupported")
    });
    public int ChunkBytes { get; init; } = 4_194_304;
    public int Batch { get; init; } = 20;
}
public sealed class Assets(IStore db, Actor actor, IObjects storage, StorageLimits limits, TimeProvider time, IAtomic atomic, IStorageCapacity? capacity = null) : ISlice
{
    public static async Task RequireReady(IStore db, Guid space, IEnumerable<Guid> values, string? kind, CancellationToken ct)
    {
        var ids = values.Distinct().ToArray();
        if (ids.Length == 0) return;
        var count = await db.Assets.CountAsync(x => x.SpaceId == space && x.Scope == "shared" && x.State == "ready" && x.Deleted == null &&
            (kind == null || x.Kind == kind) && ids.Contains(x.Id), ct);
        Require(count == ids.Length, "media.unavailable", 404);
    }
    public Task<List<UploadState>> Start(Upload[] items, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(items.Length > 0 && items.Length <= limits.Batch);
        var list = new List<UploadState>();
        long batchBytes = 0;
        var staged = new List<Asset>(items.Length);
        foreach (var item in items)
        {
            Require(item != null, "invalid");
            var asset = Asset.Start(actor.User, actor.Tenant, item!.Scope, item.Mime, item.Size, time.GetUtcNow(), item.Voice);
            Require(asset.Size <= limits.Limit(asset.Kind), "media.limit", 413);
            batchBytes = checked(batchBytes + asset.Size);
            if (item.Filename is { Length: > 0 and <= 255 } name)
            {
                var match = System.Text.RegularExpressions.Regex.Match(name, @"(?<!\d)(?:19|20)\d\d[-_]?\d\d[-_]?\d\d(?!\d)");
                if (DateOnly.TryParseExact(match.Value.Replace("-", "").Replace("_", ""), "yyyyMMdd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) asset.Suggest(date);
            }
            staged.Add(asset);
        }
        if (capacity != null) await capacity.EnsureAvailable(batchBytes, ct);
        foreach (var asset in staged)
        {
            db.Assets.Add(asset);
            list.Add(State(asset));
        }
        return list;
    }, ct);
    private static UploadState State(Asset x) => new(x.Id, x.Received, x.Size, x.State, x.Version, x.DuplicateOf);
    public Task Cancel(Guid id, CancellationToken ct) => atomic.Run(async () =>
    {
        var asset = await Owned(id, ct);
        asset.Cancel();
        return true;
    }, ct);
    public Task Retry(Guid id, CancellationToken ct) => atomic.Run(async () =>
    {
        var asset = await Owned(id, ct);
        Require(asset.State == "processing", "upload.offset", 409);
        var job = Found(await db.Jobs.SingleOrDefaultAsync(j => j.Kind == "media" && j.Target == id && j.UserId == actor.User && j.Failed, ct));
        job.Retry(time.GetUtcNow());
        return true;
    }, ct);
    private async Task<Asset> Owned(Guid id, CancellationToken ct) => Found(await db.Assets.SingleOrDefaultAsync(x =>
        x.Id == id && x.UserId == actor.User && x.CapsuleId == null && x.Deleted == null, ct));
    public async Task<UploadState> Status(Guid id, CancellationToken ct)
    {
        var state = State(await Owned(id, ct));
        return state.State == "processing" && await db.Jobs.AnyAsync(j => j.Kind == "media" && j.Target == id && j.Failed, ct)
            ? state with { State = "failed" } : state;
    }
    public async Task<UploadState> Append(Guid id, long offset, long? length, Stream body, CancellationToken ct)
    {
        Require(length is > 0 && length <= limits.ChunkBytes, "chunk.size", 413);
        var received = await db.Assets.Where(x => x.Id == id && x.UserId == actor.User && x.CapsuleId == null && x.Deleted == null)
            .Select(x => (long?)x.Received).SingleOrDefaultAsync(ct) ?? throw new Rule("missing", 404);
        Require(offset >= 0 && offset <= received, "upload.offset", 409);
        var (key, hash) = await storage.WriteChunk(body, (int)length!.Value, ct);
        var saved = false;
        try
        {
            // Stream before taking locks. Recheck the live session, owner, scope and offset at commit.
            var result = await atomic.Run(async () =>
            {
                var asset = await Owned(id, ct);
                if (offset < asset.Received)
                {
                    Require(asset.State != "cancelled" && await db.Chunks.AnyAsync(x =>
                        x.AssetId == id && x.Offset == offset && x.Hash == hash, ct), "upload.offset", 409);
                    return (State(asset), false);
                }
                asset.Append(offset, (int)length.Value, time.GetUtcNow());
                db.Chunks.Add(new Chunk { AssetId = id, Offset = offset, Key = key, Size = (int)length.Value, Hash = hash });
                if (asset.State == "processing")
                    db.Jobs.Add(new Job { Kind = "media", SessionId = actor.Session, SpaceId = asset.SpaceId, UserId = actor.User, Target = id, Due = time.GetUtcNow() });
                return (State(asset), true);
            }, ct);
            saved = result.Item2;
            return result.Item1;
        }
        finally { if (!saved) storage.Remove(key, "part"); }
    }
    public Task<List<AssetInfo>> List(
        int offset,
        CancellationToken ct,
        int? limit = null,
        string? kind = null,
        bool? voice = null,
        string? scope = null,
        string? search = null,
        DateOnly? from = null,
        DateOnly? until = null,
        string? sort = null)
    {
        var take = limit ?? 50;
        Require(take is >= 1 and <= 100);
        Require(kind is null or "" or "photo" or "video" or "audio" or "voice" or "attachment");
        Require(scope is null or "" or "shared" or "personal" or "staged");
        Require(from == null || until == null || until >= from);

        var q = db.Assets.AsNoTracking().Where(x => x.Scope != "capsule" && x.Deleted == null && x.State == "ready");
        q = scope switch
        {
            "shared" => q.Where(x => x.Scope == "shared" && x.SpaceId == actor.Tenant && x.SpaceId != null),
            "personal" or "staged" => q.Where(x => x.Scope == scope && x.SpaceId == null && x.UserId == actor.User),
            _ => q.Where(x => x.SpaceId == actor.Tenant && x.SpaceId != null || x.SpaceId == null && x.UserId == actor.User)
        };

        if (!string.IsNullOrEmpty(kind))
        {
            q = kind == "voice"
                ? q.Where(x => x.Kind == "audio" && x.Voice)
                : q.Where(x => x.Kind == kind);
        }
        if (voice.HasValue) q = q.Where(x => x.Voice == voice.Value);

        if (from.HasValue)
        {
            var start = new DateTimeOffset(from.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            q = q.Where(x => (x.Captured ?? x.Created) >= start);
        }
        if (until.HasValue && until.Value < DateOnly.MaxValue)
        {
            var end = new DateTimeOffset(until.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            q = q.Where(x => (x.Captured ?? x.Created) < end);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            Require(term.Length <= 200);
            var key = SearchText.Key(term);
            var lower = term.ToLowerInvariant();
            Guid? parsedId = Guid.TryParse(term, out var idMatch) ? idMatch : null;
            var aliasKind = lower switch
            {
                "photo" or "photos" or "image" or "images" or "picture" or "صورة" or "صوره" or "صور" => "photo",
                "video" or "videos" or "فيديو" or "فيديوهات" => "video",
                "audio" or "sound" or "music" or "صوت" or "صوتيات" => "audio",
                "attachment" or "attachments" or "file" or "files" or "document" or "مرفق" or "مرفقات" or "ملف" => "attachment",
                _ => (string?)null
            };
            var aliasVoice = lower is "voice" or "recording" or "voice note" or "memo" or "تسجيل" or "تسجيل صوتي" or "صوتي";
            var aliasMime = lower switch
            {
                "jpg" or "jpeg" => "image/jpeg",
                "png" => "image/png",
                "webp" => "image/webp",
                "heic" => "image/heic",
                "mp4" => "video/mp4",
                "webm" => "video/webm",
                "mp3" => "audio/mpeg",
                "wav" => "audio/wav",
                "ogg" => "audio/ogg",
                "aac" => "audio/aac",
                "mov" => "video/quicktime",
                "m4a" => "audio/mp4",
                "pdf" => "application/pdf",
                "txt" or "text" => "text/plain",
                "doc" or "docx" or "word" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                _ => (string?)null
            };
            q = q.Where(x =>
                (parsedId.HasValue && x.Id == parsedId.Value) ||
                x.Mime.Contains(term) ||
                x.Kind.Contains(term) ||
                (key.Length > 0 && EF.Property<string>(x, "MediaKey").Contains(key)) ||
                (aliasKind != null && x.Kind == aliasKind) ||
                (aliasVoice && x.Voice) ||
                (aliasMime != null && x.Mime == aliasMime));
        }

        var ordered = sort switch
        {
            null or "" or "newest" => q.OrderByDescending(x => x.Created).ThenBy(x => x.Id),
            "oldest" => q.OrderBy(x => x.Created).ThenBy(x => x.Id),
            "captured-desc" => q.OrderByDescending(x => x.Captured ?? x.Created).ThenBy(x => x.Id),
            "captured-asc" => q.OrderBy(x => x.Captured ?? x.Created).ThenBy(x => x.Id),
            "size-desc" => q.OrderByDescending(x => x.Size).ThenBy(x => x.Id),
            "size-asc" => q.OrderBy(x => x.Size).ThenBy(x => x.Id),
            "duration-desc" => q.OrderByDescending(x => x.Seconds ?? -1d).ThenBy(x => x.Id),
            _ => throw new Rule("sort.invalid")
        };

        return ordered.Skip(Math.Max(0, offset)).Take(take)
            .Select(x => new AssetInfo(x.Id, x.Scope, x.Mime, x.Kind, x.Size, x.Width, x.Height, x.Version, x.Seconds, x.Voice, x.Captured, x.Created))
            .ToListAsync(ct);
    }
    public async Task<Download> Read(Guid id, bool preview, bool original, CancellationToken ct, bool playback = false, string? size = null)
    {
        var asset = await db.Assets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Scope != "capsule" &&
            x.Deleted == null && x.State == "ready" &&
            (x.SpaceId == actor.Tenant && x.SpaceId != null || x.SpaceId == null && x.UserId == actor.User), ct);
        if (asset == null && actor.Tenant is Guid tenantId)
            asset = await db.SpaceMemberAvatar(tenantId, id, ct);
        asset = Found(asset);
        async Task<bool> Available(CancellationToken token)
        {
            if (await db.Assets.AsNoTracking().AnyAsync(x => x.Id == id && x.State == "ready" &&
                x.Deleted == null && x.Scope != "capsule" &&
                (x.SpaceId != null && x.SpaceId == actor.Tenant || x.SpaceId == null && x.UserId == actor.User), token))
                return true;
            return actor.Tenant is Guid sid && await db.SpaceMemberAvatar(sid, id, token) != null;
        }
        Require(!(original && (preview || playback)) && !(preview && playback));
        if (size != null)
        {
            Require(size is "small" or "preview" && asset.Kind is "photo" or "video" && !original && !playback);
            try { return new(storage.Read(asset.PreviewKey ?? id, size), "image/jpeg", Eligible: Available); }
            catch (FileNotFoundException) { return new(storage.Read(asset.PreviewKey ?? id, "thumb"), "image/jpeg", Eligible: Available); }
        }
        if (playback)
        {
            Require(asset.Kind is "video" or "audio");
            return new(storage.Read(id, "play"), asset.Kind == "video" ? "video/mp4" : "audio/mpeg", Eligible: Available);
        }
        Require(!preview || asset.Kind != "attachment");
        var audio = asset.Kind == "audio";
        return new(storage.Read(preview ? asset.PreviewKey ?? id : id, preview ? (audio ? "sample" : "thumb") : "original"), preview ? (audio ? "audio/mpeg" : "image/jpeg") : asset.Mime,
            original || asset.Kind == "attachment" ? id.ToString() : null, Available);
    }
}
