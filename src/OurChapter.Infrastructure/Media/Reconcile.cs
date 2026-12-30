using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Options;
namespace OurChapter.Infrastructure.Media;

internal sealed class Reconcile(StorageMaintenance storage, OurChapterDbContext db, TimeProvider clock, Access access, IPrivateVolume files) : IJobHandler
{
    public string Kind => "reconcile";
    public async Task Run(Job job, CancellationToken ct)
    {
        var start = clock.GetUtcNow();
        bool more;
        do
        {
            Require(job.SessionId.HasValue && await access.Bind(job.UserId, job.SessionId.Value, ct) &&
                await db.UserClaims.AnyAsync(c => c.UserId == job.UserId && c.ClaimType == "permission" && c.ClaimValue == "storage.manage", ct), "denied", 403);
            Require(await db.Jobs.AnyAsync(x => x.Id == job.Id && x.Lease == job.Lease && x.Due > clock.GetUtcNow() && !x.CancelRequested, ct), "job.stopped", 409);
            more = await Inventory(job, ct);
            await storage.Verify(start, ct);
            db.ChangeTracker.Clear();
        } while (more || await db.Artifacts.AnyAsync(x => x.Published && (x.Verified == null || x.Verified < start), ct));
    }

    private async Task<bool> Inventory(Job job, CancellationToken ct)
    {
        // A storage operator may account for legacy objects across tenants. No payload
        // or identity leaves the worker, and an absent original never becomes a good one.
        var known = db.Artifacts.Where(x => x.Published);
        var assets = await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
            .Where(a => a.State == "ready" && !known.Any(f => f.Target == a.Id && f.Variant == "original"))
            .OrderBy(a => a.Id).Take(25).Select(a => new { a.Id, a.Kind, a.Size, a.Digest, a.PreviewKey }).ToListAsync(ct);
        var exports = await db.Publications.Where(p => p.State == "ready" && !known.Any(f => f.Target == p.Id))
            .OrderBy(p => p.Id).Take(25).Select(p => new { p.Id, p.Kind }).ToListAsync(ct);
        var ids = assets.Select(a => a.Id).Concat(exports.Select(e => e.Id)).ToArray();
        var existing = (await known.Where(x => ids.Contains(x.Target)).Select(x => new { x.Target, x.Variant }).ToListAsync(ct))
            .Select(x => (x.Target, x.Variant)).ToHashSet();
        async Task Record(Guid target, string variant, long? size = null, string? expected = null)
        {
            if (!existing.Add((target, variant))) return;
            long? actual = null;
            string? digest = null;
            if (File.Exists(files.FilePath(target, variant)))
            {
                await using var stream = files.Read(target, variant);
                actual = stream.Length;
                digest = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
            }
            var now = clock.GetUtcNow();
            db.Artifacts.Add(new Artifact
            {
                JobId = job.Id,
                Lease = job.Lease!.Value,
                Temporary = Guid.NewGuid(),
                Target = target,
                Variant = variant,
                Published = true,
                Created = now,
                Verified = now,
                Bytes = size ?? actual ?? 0,
                Digest = expected ?? digest ?? "",
                Fault = actual == null ? "missing" : size != null && size != actual || expected != null && digest != expected ? "checksum" : null
            });
        }
        foreach (var asset in assets)
        {
            await Record(asset.Id, "original", asset.Size, asset.Digest);
            if (asset.Kind != "attachment" && asset.PreviewKey == null)
                await Record(asset.Id, asset.Kind == "audio" ? "sample" : "thumb");
            if (asset.Kind is "video" or "audio") await Record(asset.Id, "play");
        }
        foreach (var file in exports) await Record(file.Id, file.Kind == "pdf" ? "pdf" : "zip");
        await db.SaveChangesAsync(ct);
        return assets.Count == 25 || exports.Count == 25;
    }
}

internal sealed class RetirePreviews(OurChapterDbContext db, IPrivateVolume files) : IJobHandler
{
    public string Kind => "retire-previews";
    public async Task Run(Job job, CancellationToken ct)
    {
        Require(!await db.Jobs.AnyAsync(j => j.Kind == "backup" && j.Lease != null && !j.Done, ct), "backup.active", 409);
        // Only a superseded preview set may be retired. The original has a different suffix.
        Require(!await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(a =>
            (a.PreviewKey ?? a.Id) == job.Target && a.State == "ready", ct), "dependency", 409);
        foreach (var variant in new[] { "small", "thumb", "preview" }) files.Remove(job.Target, variant);
        await db.Artifacts.Where(x => x.Target == job.Target && (x.Variant == "small" || x.Variant == "thumb" || x.Variant == "preview"))
            .ExecuteDeleteAsync(ct);
    }
}

internal sealed class Derivatives(OurChapterDbContext db, Operations operations, Actor actor, Access access, IPrivateVolume files,
    Application.Library.StorageLimits limits, TimeProvider time, MediaToolOptions tools, WorkerOptions workerOptions, ILogger<Derivatives> logger) : StagedJob(files)
{
    public override string Kind => "derivatives";
    private sealed record Input(Guid id, int version);
    private async Task<Asset> Get(Job job, CancellationToken ct)
    {
        Require(job.SessionId.HasValue && await access.Bind(job.UserId, job.SessionId.Value, ct) && actor.Space == job.SpaceId, "auth.denied", 403);
        var row = await operations.Get(job.Target, Kind, ct);
        var input = JsonSerializer.Deserialize<Input>(row.Parameters!)!;
        return Found(await db.Assets.SingleOrDefaultAsync(x => x.SpaceId == job.SpaceId && x.Id == input.id &&
            x.Version == input.version && x.Scope == "shared" && x.Deleted == null && x.State == "ready" && x.Kind == "photo", ct));
    }
    public override async Task Run(Job job, CancellationToken ct)
    {
        var asset = await Get(job, ct);
        await using var stream = Files.Read(asset.Id, "original");
        Require(stream.Length == asset.Size && (asset.Digest == null || Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)) == asset.Digest), "media.corrupt");
        var threads = workerOptions.EffectiveFfmpegThreads.ToString(CultureInfo.InvariantCulture);
        var workingDir = Processor.ResolveWorkingDirectory(tools, Files.Root, logger);
        var timeout = TimeSpan.FromSeconds(workerOptions.FfmpegTimeoutSeconds);
        foreach (var (name, size) in new[] { ("small", limits.Small), ("thumb", limits.Thumbnail), ("preview", limits.Preview) })
            await Processor.Execute(tools.ResolveFfmpeg(), ["-nostdin", "-threads", threads, "-v", "error", "-protocol_whitelist", "file",
                "-i", Files.FilePath(asset.Id, "original"), "-map_metadata", "-1", "-frames:v", "1", "-vf", Inspection.Scale(size),
                "-c:v", "mjpeg", "-f", "image2", Files.FilePath(Stage(name), "tmp")], ct, timeout, workingDir, "ffmpeg", logger);
    }
    public override async Task<bool> Complete(Job job, CancellationToken ct)
    {
        var asset = await Get(job, ct);
        var previous = asset.PreviewKey ?? asset.Id;
        asset.ReplacePreviews(asset.Version, job.Target);
        db.Jobs.Add(new Job
        {
            Kind = "retire-previews",
            Target = previous,
            SpaceId = job.SpaceId,
            UserId = job.UserId,
            Due = time.GetUtcNow().AddMinutes(15)
        });
        (await operations.Get(job.Target, Kind, ct)).Finish(asset.Id, asset.Version);
        return true;
    }
}
