using OurChapter.Application.Library;
using OurChapter.Application.Governance;
using System.Security.Cryptography;
namespace OurChapter.Infrastructure.Media;

public sealed class StorageMaintenance(OurChapterDbContext db, IPrivateVolume files, StorageLimits limits, TimeProvider clock)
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

        await ReconcileStages(cutoff, ct);
        await db.Set<StagedPart>().Where(p => p.Expires < clock.GetUtcNow()).ExecuteDeleteAsync(ct);
        // Recover orphaned staging files left by process termination. Never infer permission to erase durable originals.
        if (Directory.Exists(files.Root))
        {
            var active = await db.Jobs.AnyAsync(x => x.Lease != null && x.Due > clock.GetUtcNow(), ct);
            foreach (var path in Directory.EnumerateFiles(files.Root))
            {
                ct.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(path);
                if (ext is not (".part" or ".tmp" or ".render") || File.GetLastWriteTimeUtc(path) >= cutoff.UtcDateTime ||
                    !Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)) continue;
                if (ext != ".part" && active) continue;
                if (await db.Set<StagedPart>().AnyAsync(p => p.Id == id, ct) || await db.Chunks.AnyAsync(c => c.Key == id, ct) || await db.Artifacts.AnyAsync(x => x.Temporary == id &&
                    db.Jobs.Any(j => j.Id == x.JobId && x.Lease == j.Lease), ct)) continue;
                var suspect = await db.Set<Orphan>().FindAsync([id, ext], ct);
                if (suspect == null) db.Add(new Orphan { ObjectId = id, Variant = ext, Seen = clock.GetUtcNow() });
                else if (suspect.Seen <= clock.GetUtcNow().AddMinutes(-15))
                {
                    files.Remove(id, ext[1..]);
                    db.Remove(suspect);
                }
            }
        }
        await db.SaveChangesAsync(ct);
        return expired.Count;
    }
    private async Task ReconcileStages(DateTimeOffset cutoff, CancellationToken ct)
    {
        var abandoned = await db.Artifacts.Where(a => !a.Published && (a.Created < cutoff ||
            db.Jobs.Any(j => j.Id == a.JobId && j.Done)) &&
            !db.Jobs.Any(j => j.Id == a.JobId && j.Lease != null)).OrderBy(a => a.Created).Take(100).ToListAsync(ct);
        foreach (var row in abandoned)
        {
            var path = files.FilePath(row.Target, row.Variant);
            var final = File.Exists(path);
            var ours = false;
            if (final)
            {
                await using var stream = files.Read(row.Target, row.Variant);
                ours = stream.Length == row.Bytes && Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)) == row.Digest;
            }
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (await db.Jobs.AnyAsync(j => j.Id == row.JobId && j.Lease != null, ct)) continue;
            var committed = await db.Artifacts.AnyAsync(a => a.Target == row.Target && a.Variant == row.Variant && a.Published, ct)
                || await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(a => (a.Id == row.Target || a.PreviewKey == row.Target) && a.State == "ready", ct)
                || await db.Publications.AnyAsync(p => p.Id == row.Target && p.State == "ready", ct);
            if (ours && !committed) files.Remove(row.Target, row.Variant);
            files.Remove(row.Temporary, "tmp");
            db.Remove(row);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }
    public async Task<StorageUsage> Usage(Guid space, Guid user, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        Require(await db.Members.AnyAsync(m => m.SpaceId == space && m.UserId == user &&
            db.Spaces.Any(s => s.Id == space && !s.Restricted) && db.Users.Any(u => u.Id == user && !u.Suspended && !u.ErasureRequested), ct), "denied", 403);
        var assets = db.Assets.IgnoreQueryFilters(["ActorVisibility"]).Where(a => a.SpaceId == space && a.Scope == "shared");
        var ready = assets.Where(a => a.State == "ready" && a.Deleted == null);
        var inventory = db.Artifacts.Where(x => x.Published);
        var physical = await ready.SumAsync(a => a.Size, ct);
        var trash = await assets.Where(a => a.Deleted != null && a.State == "ready").SumAsync(a => a.Size, ct);
        var variants = await inventory.Where(x => x.Variant != "original" && ready.Any(a => (a.PreviewKey ?? a.Id) == x.Target))
            .SumAsync(x => x.Bytes, ct);
        var artifacts = await inventory.Where(x => db.Publications.Any(p => p.SpaceId == space && p.UserId == user && p.State == "ready" &&
            p.Until > now && p.Id == x.Target)).SumAsync(x => x.Bytes, ct);
        var temp = await db.Chunks.Where(c => assets.Any(a => a.Id == c.AssetId && a.UserId == user && a.Deleted == null))
            .SumAsync(x => (long)x.Size, ct);
        var logical = await db.Set<MemoryPhoto>().IgnoreQueryFilters(["ActorVisibility"]).Where(p => p.SpaceId == space &&
            db.Memories.IgnoreQueryFilters(new[] { "ActorVisibility" }).Any(m => m.SpaceId == space && m.Id == p.MemoryId && m.Deleted == null))
            .Join(ready, p => p.AssetId, a => a.Id, (p, a) => a.Size).SumAsync(ct);
        return new(DateOnly.FromDateTime(now.UtcDateTime), physical, variants, artifacts, temp, trash, logical);
    }
    public async Task Snapshot(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var rows = await db.Members.Where(m => db.Spaces.Any(s => s.Id == m.SpaceId && !s.Restricted) &&
            db.Users.Any(u => u.Id == m.UserId && !u.Suspended && !u.ErasureRequested) &&
            !db.Set<DailyUsage>().Any(d => d.SpaceId == m.SpaceId && d.UserId == m.UserId && d.Day == today))
            .OrderBy(m => m.UserId).Take(100).ToListAsync(ct);
        foreach (var m in rows)
        {
            var usage = await Usage(m.SpaceId, m.UserId, ct);
            db.Add(new DailyUsage
            {
                SpaceId = m.SpaceId,
                UserId = m.UserId,
                Day = usage.Day,
                Originals = usage.Originals,
                Derivatives = usage.Derivatives,
                Artifacts = usage.Artifacts,
                Temporary = usage.Temporary,
                Referenced = usage.Referenced,
                Retained = usage.Retained
            });
        }
        await db.SaveChangesAsync(ct);
    }
    public async Task Verify(DateTimeOffset before, CancellationToken ct)
    {
        var rows = await db.Artifacts.Where(x => x.Published && (x.Verified == null || x.Verified < before))
            .OrderBy(x => x.Verified).ThenBy(x => x.Id).Take(100).ToListAsync(ct);
        foreach (var row in rows)
        {
            row.Verified = clock.GetUtcNow();
            var path = files.FilePath(row.Target, row.Variant);
            if (!File.Exists(path)) { row.Fault = "missing"; continue; }
            await using var stream = files.Read(row.Target, row.Variant);
            row.Fault = row.Bytes == stream.Length && Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)) == row.Digest ? null : "checksum";
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
    public async Task<int> Missing(int offset, CancellationToken ct)
    {
        var items = await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
            .Where(x => x.State == "ready").OrderBy(x => x.Id).Skip(offset).Take(250)
            .Select(x => new { x.Id, x.Kind, x.Size, x.PreviewKey }).ToListAsync(ct);
        return items.Count(x => !File.Exists(files.FilePath(x.Id, "original")) || new FileInfo(files.FilePath(x.Id, "original")).Length != x.Size ||
            x.Kind != "attachment" && !File.Exists(files.FilePath(x.PreviewKey ?? x.Id, x.Kind == "audio" ? "sample" : "thumb")) ||
            x.Kind is "video" or "audio" && !File.Exists(files.FilePath(x.Id, "play")));
    }
}
