using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using OurChapter.Application.Library;

namespace OurChapter.Infrastructure.Media;

internal sealed class WaitingForAssets : Exception;
internal class ImportJob(IServiceScopeFactory scopes, OurChapterDbContext db) : BatchJob(scopes)
{
    public override string Kind => "import";
    public override async Task Run(Job job, CancellationToken ct)
    {
        if (Kind == "import")
        {
            var json = await db.Operations.Where(o => o.Id == job.Target && o.UserId == job.UserId && o.SpaceId == job.SpaceId && o.Kind == Kind)
                .Select(o => o.Output).SingleAsync(ct);
            var ids = JsonSerializer.Deserialize<Guid[]>(json!)!;
            if (await db.Jobs.AnyAsync(j => j.SpaceId == job.SpaceId && j.UserId == job.UserId && j.Kind == "media" &&
                ids.Contains(j.Target) && !j.Done && !j.Failed, ct)) throw new WaitingForAssets();
        }
        await base.Run(job, ct);
    }
    protected override Task<Receipt> Apply(IServiceProvider services, Operation row, OperationItem item, CancellationToken ct) =>
        services.GetRequiredService<Imports>().Apply(item, ct);
}
internal sealed class ReversalJob(IServiceScopeFactory scopes, OurChapterDbContext db) : ImportJob(scopes, db)
{
    public override string Kind => "reverse";
}

internal sealed class ImportReader(IPrivateVolume files, Processor scanner, StorageLimits limits, Operations operations,
    IAtomic atomic, Actor actor, OurChapterDbContext db, TimeProvider clock) : IImportReader
{
    private sealed record Original(Guid Id, string Path, string Mime, long Size, string? Digest, bool Voice = false);
    private sealed record Manifest(int Schema, Original[]? Originals, ImportEntry[]? Memories, ImportCategory[]? Categories);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 12 };
    private readonly List<Guid> staging = [];
    private async Task<T> Read<T>(Stream stream, CancellationToken ct) where T : class =>
        Found(await JsonSerializer.DeserializeAsync<T>(stream, Json, ct));
    public async Task<Receipt> Preview(Guid operation, string format, Stream input, CancellationToken ct)
    {
        Require(actor.Space != Guid.Empty && operation != Guid.Empty && format is "json" or "csv" or "zip");
        var temp = Guid.NewGuid();
        var commitStarted = false;
        try
        {
            var buffer = new byte[65536];
            await using (var output = files.Create(temp, "tmp"))
            {
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    Require(output.Length + n <= (format == "zip" ? 512_000_000 : 4_000_000), "import.size", 413);
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            await using var stream = files.Read(temp, "tmp");
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
            stream.Position = 0;
            ImportManifest manifest;
            if (format == "zip") manifest = await Archive(stream, ct);
            else if (format == "csv") manifest = await Csv(stream, ct);
            else
            {
                var request = await Read<Manifest>(stream, ct);
                Require(request.Schema == 1, "import.schema");
                manifest = new(1, Found(request.Memories), [], request.Categories);
            }
            Require(manifest.Memories.Length is > 0 and <= 500 && manifest.Memories.All(e => e != null && e.Id != Guid.Empty &&
                e.Content?.Photos is { Length: > 0 and <= 100 } && e.Content.Categories is { Length: > 0 and <= 100 }) &&
                manifest.Memories.DistinctBy(e => e.Id).Count() == manifest.Memories.Length, "import.manifest");
            if (manifest.Categories is { } labels)
                Require(labels.Length <= 2000 && labels.All(c => c != null && c.Id != Guid.Empty && c.Name is { Length: > 0 and <= 200 }) &&
                    labels.DistinctBy(c => c.Id).Count() == labels.Length, "import.manifest");
            if (format != "zip") await Assets.RequireReady(db, actor.Space, manifest.Memories
                .SelectMany(x => x.Content.Photos.Concat(x.Content.Extras ?? [])), null, ct);
            var result = await atomic.Run(async () =>
            {
                var (row, replay) = await operations.Start(operation, "preview", new { format, hash }, ct, lifetime: TimeSpan.FromHours(24));
                if (!replay)
                {
                    row.Publish(JsonSerializer.Serialize(manifest));
                    foreach (var key in staging) db.Add(new StagedPart { Id = key, Preview = row.Id, SpaceId = actor.Space, Expires = row.Expires!.Value });
                    commitStarted = true;
                }
                return new Receipt(row.Id, row.Version);
            }, ct);
            return result;
        }
        catch (Exception ex) when (ex is Microsoft.VisualBasic.FileIO.MalformedLineException or InvalidDataException or JsonException or FormatException or EndOfStreamException)
        { throw new Rule("import.manifest"); }
        finally
        {
            files.Remove(temp, "tmp");
            if (!commitStarted) foreach (var key in staging) files.Remove(key, "part");
        }
    }

    private static async Task<ImportManifest> Csv(Stream input, CancellationToken ct)
    {
        using var reader = new StreamReader(input);
        Require(await reader.ReadLineAsync(ct) == "id,title,date,photo,category", "import.schema");
        var rows = new List<ImportEntry>();
        using var csv = new Microsoft.VisualBasic.FileIO.TextFieldParser(reader) { HasFieldsEnclosedInQuotes = true };
        csv.SetDelimiters(",");
        while (!csv.EndOfData)
        {
            ct.ThrowIfCancellationRequested();
            var columns = Found(csv.ReadFields());
            Require(columns.Length == 5 && rows.Count < 500, "import.manifest");
            rows.Add(new(Guid.Parse(columns[0]), new(columns[1], DateOnly.ParseExact(columns[2], "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture), [Guid.Parse(columns[3])], [Guid.Parse(columns[4])])));
        }
        return new(1, rows.ToArray(), []);
    }

    private async Task<ImportManifest> Archive(Stream stream, CancellationToken ct)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, ct);
        Require(header.AsSpan().SequenceEqual("PK\x03\x04"u8), "import.signature");
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        Require(zip.Entries.Count is > 0 and <= 2000, "import.size", 413);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var path = entry.FullName;
            var type = (entry.ExternalAttributes >> 16) & 0xf000;
            Require(path.Length is > 0 and <= 200 && !path.Any(c => char.IsControl(c) || c is ':' or '\\') &&
                path.Split('/').All(p => p is not ("" or "." or "..")) && type is 0 or 0x8000 &&
                (entry.ExternalAttributes & 0x400) == 0 && !entry.IsEncrypted &&
                !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && entries.TryAdd(path, entry), "import.path");
            Require(entry.Length <= 500_000_000 && entry.Length <= Math.Max(1, entry.CompressedLength) * 100 &&
                (total += entry.Length) <= 1_000_000_000, "import.size", 413);
            if (!path.StartsWith("originals/", StringComparison.Ordinal)) Require(path.EndsWith(".json", StringComparison.Ordinal) && entry.Length <= 8_000_000, "import.path");
        }
        stream.Position = 0;
        await scanner.Scan(stream, ct);
        var index = Found(entries.GetValueOrDefault("manifest.json"));
        await using var indexStream = await index.OpenAsync(ct);
        var manifest = await Read<Manifest>(indexStream, ct);
        Require(manifest.Schema == 1, "import.schema");
        var rows = new List<ImportEntry>();
        foreach (var entry in entries.Values.Where(x => x.FullName.StartsWith("memories/", StringComparison.Ordinal)))
        {
            Require(entry.Length <= 262144 && rows.Count < 500, "import.size", 413);
            await using var source = await entry.OpenAsync(ct);
            var memory = await Read<MemoryContent>(source, ct);
            rows.Add(new(Guid.Parse(Path.GetFileNameWithoutExtension(entry.Name)), memory));
        }
        Require(rows.All(x => x.Content.Photos is { Length: > 0 and <= 100 }), "import.manifest");
        var required = rows.SelectMany(x => x.Content.Photos.Concat(x.Content.Extras ?? [])).ToHashSet();
        var media = new List<ImportFile>();
        var seen = new HashSet<Guid>();
        foreach (var file in Found(manifest.Originals))
        {
            Require(file != null && file.Id != Guid.Empty && file.Path == "originals/" + file.Id && seen.Add(file.Id), "import.manifest");
            if (!required.Remove(file!.Id)) continue;
            var entry = Found(entries.GetValueOrDefault(file.Path));
            var kind = Asset.Start(actor.User, actor.Space, "shared", file.Mime, file.Size, clock.GetUtcNow(), file.Voice).Kind;
            Require(entry.Length == file.Size && entry.Length <= limits.Limit(kind), "import.size", 413);
            await using var part = await entry.OpenAsync(ct);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var chunks = new List<Chunk>();
            var bytes = new byte[(int)Math.Min(entry.Length, limits.ChunkBytes)];
            for (long offset = 0; offset < entry.Length;)
            {
                var length = (int)Math.Min(bytes.Length, entry.Length - offset);
                await part.ReadExactlyAsync(bytes.AsMemory(0, length), ct);
                if (offset == 0) Require(Processor.Signature(bytes.AsSpan(0, length), file.Mime), "media.signature");
                digest.AppendData(bytes, 0, length);
                using var slice = new MemoryStream(bytes, 0, length, false);
                var (key, checksum) = await files.WriteChunk(slice, length, ct);
                staging.Add(key);
                chunks.Add(new() { Offset = offset, Size = length, Key = key, Hash = checksum });
                offset += length;
            }
            Require(part.ReadByte() == -1, "import.size");
            var hash = Convert.ToHexString(digest.GetHashAndReset());
            Require(file.Digest == null || hash == file.Digest, "media.corrupt");
            media.Add(new(file.Id, file.Mime, file.Size, hash, chunks.ToArray(), file.Voice));
        }
        Require(required.Count == 0, "import.manifest");
        ImportCategory[]? labels = null;
        if (entries.TryGetValue("categories.json", out var catalog))
        {
            await using var source = await catalog.OpenAsync(ct);
            labels = await Read<ImportCategory[]>(source, ct);
        }
        return new(1, rows.ToArray(), media.ToArray(), labels);
    }
}
