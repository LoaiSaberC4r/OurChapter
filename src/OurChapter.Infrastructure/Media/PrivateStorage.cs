using System.Security.Cryptography;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Options;
namespace OurChapter.Infrastructure.Media;

// FFmpeg, Chromium and backup jobs require a private mounted workspace.
// Staging and final objects must share a volume with atomic replacement.
public interface IPrivateVolume : IObjects
{
    string Root { get; }
    string FilePath(Guid key, string variant);
    FileStream Create(Guid key, string variant);
    void Promote(Guid temporary, Guid target, string variant);
}

public sealed class PrivateStorage : IPrivateVolume
{
    private readonly Func<string> resolveRoot;

    public PrivateStorage(DeploymentPaths paths)
    {
        resolveRoot = () => paths.StorageRoot ?? throw new InvalidOperationException("Set Storage:Root");
    }

    public PrivateStorage(IConfiguration config)
    {
        resolveRoot = () => Path.GetFullPath(config["Storage:Root"] ?? throw new InvalidOperationException("Set Storage:Root"));
    }

    public string Root => resolveRoot();
    public string FilePath(Guid key, string variant)
    {
        if (variant is not ("original" or "small" or "preview" or "part" or "thumb" or "sample" or "play" or "print" or "zip" or "pdf" or "tmp" or "render" or "catalog"))
            throw new ArgumentOutOfRangeException(nameof(variant));
        return Path.Combine(Root, key.ToString("N") + "." + variant);
    }
    public Stream Read(Guid key, string variant) => new FileStream(FilePath(key, variant), FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
    public void Remove(Guid key, string variant) => File.Delete(FilePath(key, variant));
    public void Promote(Guid temporary, Guid target, string variant) =>
        File.Move(FilePath(temporary, "tmp"), FilePath(target, variant), true);
    public FileStream Create(Guid key, string variant)
    {
        Directory.CreateDirectory(Root);
        return new(FilePath(key, variant), FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
    }
    public async Task<(Guid Key, string Hash)> WriteChunk(Stream stream, int length, CancellationToken ct)
    {
        var key = Guid.NewGuid();
        try
        {
            await using var output = Create(key, "part");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var bytes = new byte[65536];
            while (length > 0)
            {
                var n = await stream.ReadAsync(bytes.AsMemory(0, Math.Min(length, bytes.Length)), ct);
                Require(n > 0, "chunk.incomplete");
                hash.AppendData(bytes, 0, n);
                await output.WriteAsync(bytes.AsMemory(0, n), ct);
                length -= n;
            }
            return (key, Convert.ToHexString(hash.GetHashAndReset()));
        }
        catch { Remove(key, "part"); throw; }
    }
}

internal sealed class StorageCapacity(OurChapterDbContext db, IPrivateVolume files, StorageLimits limits) : IStorageCapacity
{
    public async Task EnsureAvailable(long additionalBytes, CancellationToken ct)
    {
        if (additionalBytes <= 0) return;
        if (limits.ReserveFreeBytes > 0)
        {
            Directory.CreateDirectory(files.Root);
            var root = Path.GetPathRoot(files.Root);
            if (!string.IsNullOrEmpty(root))
            {
                try
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady)
                        Require(drive.AvailableFreeSpace - additionalBytes >= limits.ReserveFreeBytes, "storage.quota", 507);
                }
                catch (ArgumentException) { }
                catch (IOException) { }
            }
        }
        if (limits.QuotaBytes <= 0) return;
        // Account for originals (including retained soft-deleted assets), published derivatives/exports, and active chunks.
        var originals = await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
            .Where(a => a.State == "ready" || a.State == "processing" || a.State == "uploading")
            .SumAsync(a => (long?)a.Size, ct) ?? 0L;
        var derivatives = await db.Artifacts.AsNoTracking()
            .Where(a => a.Published && a.Variant != "original")
            .SumAsync(a => (long?)a.Bytes, ct) ?? 0L;
        var tempParts = await db.Chunks.AsNoTracking()
            .SumAsync(c => (long?)c.Size, ct) ?? 0L;
        var projected = checked(originals + derivatives + tempParts + additionalBytes);
        Require(projected <= limits.QuotaBytes, "storage.quota", 507);
    }
}
