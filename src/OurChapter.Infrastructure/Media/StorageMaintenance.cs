using OurChapter.Application.Library;
namespace OurChapter.Infrastructure.Media;

public sealed class StorageMaintenance(OurChapterDbContext db, PrivateStorage files, StorageLimits limits, TimeProvider clock)
{
    public async Task<int> Sweep(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow().AddHours(-Math.Max(1, limits.IdleHours));
        var all = db.Assets.IgnoreQueryFilters(["ActorVisibility"]);
        var expired = await all.Where(x => x.State == "cancelled" ||
            x.State == "uploading" && (x.LastActivity ?? x.Created) < cutoff).OrderBy(x => x.Created).Take(50).ToListAsync(ct);
        var ids = expired.Select(x => x.Id).ToArray();
        var parts = await db.Chunks.Where(x => ids.Contains(x.AssetId)).ToListAsync(ct);
        db.Chunks.RemoveRange(parts);
        db.Assets.RemoveRange(expired);
        await db.SaveChangesAsync(ct);
        foreach (var part in parts) files.Remove(part.Key, "part");

        // Recover orphaned staging files left by process termination. Never infer permission to erase durable originals.
        if (Directory.Exists(files.Root))
        {
            foreach (var path in Directory.EnumerateFiles(files.Root))
            {
                ct.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(path);
                if (ext is not (".part" or ".tmp" or ".render") || File.GetLastWriteTimeUtc(path) >= cutoff.UtcDateTime ||
                    !Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)) continue;
                if (ext != ".part" || !await db.Chunks.AnyAsync(c => c.Key == id, ct)) files.Remove(id, ext[1..]);
            }
        }
        return expired.Count;
    }
    public async Task<int> Missing(int offset, CancellationToken ct)
    {
        var items = await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
            .Where(x => x.State == "ready").OrderBy(x => x.Id).Skip(offset).Take(250)
            .Select(x => new { x.Id, x.Kind, x.Size }).ToListAsync(ct);
        return items.Count(x => !File.Exists(files.FilePath(x.Id, "original")) || new FileInfo(files.FilePath(x.Id, "original")).Length != x.Size ||
            x.Kind != "attachment" && !File.Exists(files.FilePath(x.Id, x.Kind == "audio" ? "sample" : "thumb")) ||
            x.Kind is "video" or "audio" && !File.Exists(files.FilePath(x.Id, "play")));
    }
}
