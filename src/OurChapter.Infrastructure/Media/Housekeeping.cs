using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Journey;
using OurChapter.Infrastructure.Options;
namespace OurChapter.Infrastructure.Media;

internal sealed class PartCleanup(OurChapterDbContext db, IObjects files) : IJobHandler
{
    public string Kind => "parts";
    public async Task Run(Job job, CancellationToken ct)
    {
        Require(!await db.Jobs.AnyAsync(j => j.Kind == "backup" && j.Lease != null && !j.Done, ct), "backup.active", 409);
        // Only discard the temporary pieces once the durable original is available.
        if (!await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.Id == job.Target && x.UserId == job.UserId &&
            (x.State == "ready" || x.State == "duplicate") && (x.SpaceId == job.SpaceId || job.SpaceId == null && x.Scope == "shared"), ct)) return;
        var rows = await db.Chunks.Where(x => x.AssetId == job.Target).ToListAsync(ct);
        foreach (var item in rows) files.Remove(item.Key, "part");
        var ids = rows.Select(r => r.Key).ToArray();
        db.RemoveRange(await db.Set<StagedPart>().Where(p => ids.Contains(p.Id)).ToListAsync(ct));
        db.Chunks.RemoveRange(rows);
    }
}
internal sealed class Housekeeping(IServiceScopeFactory scopes, TimeProvider time, WorkerOptions options, ILogger<Housekeeping> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.HousekeepingIntervalMinutes), time);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sp = scope.ServiceProvider;
                var db = sp.GetRequiredService<OurChapterDbContext>();
                var files = sp.GetRequiredService<IObjects>();
                var now = time.GetUtcNow();
                await sp.GetRequiredService<Accounts.ProtectedTokens>().ProtectLegacy(stoppingToken);
                await sp.GetRequiredService<Governance.Backups>().Schedule(stoppingToken);
                if (await db.Jobs.AnyAsync(j => j.Kind == "backup" && j.Lease != null && j.Due > now, stoppingToken)) continue;
                await sp.GetRequiredService<StorageMaintenance>().Sweep(stoppingToken);
                var expired = await db.Publications.Where(x => x.Until <= now || x.State == "revoked").OrderBy(x => x.Until).Take(100).ToListAsync(stoppingToken);
                foreach (var item in expired)
                {
                    files.Remove(item.Id, item.Kind == "pdf" ? "pdf" : "zip");
                    await db.Artifacts.Where(x => x.Target == item.Id).ExecuteDeleteAsync(stoppingToken);
                    db.Publications.Remove(item);
                }
                await db.SaveChangesAsync(stoppingToken);
                await sp.GetRequiredService<Reminders>().Run(stoppingToken);
                await sp.GetRequiredService<Governance.Retention>().Run(stoppingToken);
                await sp.GetRequiredService<StorageMaintenance>().Snapshot(stoppingToken);
                await sp.GetRequiredService<StorageMaintenance>().Verify(now.AddDays(-7), stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Maintenance failed with {Failure}", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
