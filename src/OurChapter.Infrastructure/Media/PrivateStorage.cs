using System.Security.Cryptography;
using OurChapter.Application.Library;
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

public sealed class PrivateStorage(IConfiguration config) : IPrivateVolume
{
    public string Root => Path.GetFullPath(config["Storage:Root"] ?? throw new InvalidOperationException("Set Storage:Root"));
    public string FilePath(Guid key, string variant)
    {
        if (variant is not ("original" or "small" or "preview" or "part" or "thumb" or "sample" or "play" or "print" or "zip" or "pdf" or "tmp" or "render"))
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
