using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Journey;
namespace OurChapter.Infrastructure.Media;

internal sealed class PartCleanup(OurChapterDbContext db, IObjects files) : IJobHandler
{
    public string Kind => "parts";
    public async Task Run(Job job, CancellationToken ct)
    {
        // Only discard the temporary pieces once the durable original is available.
        if (!await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.Id == job.Target && x.UserId == job.UserId &&
            (x.State == "ready" || x.State == "duplicate") && (x.SpaceId == job.SpaceId || job.SpaceId == null && x.Scope == "shared"), ct)) return;
        var rows = await db.Chunks.Where(x => x.AssetId == job.Target).ToListAsync(ct);
        foreach (var item in rows) files.Remove(item.Key, "part");
        db.Chunks.RemoveRange(rows);
    }
}
internal sealed class Housekeeping(IServiceScopeFactory scopes, TimeProvider time, ILogger<Housekeeping> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), time);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sp = scope.ServiceProvider;
                var db = sp.GetRequiredService<OurChapterDbContext>();
                var files = sp.GetRequiredService<IObjects>();
                var now = time.GetUtcNow();
                await sp.GetRequiredService<StorageMaintenance>().Sweep(stoppingToken);
                var expired = await db.Publications.Where(x => x.Until <= now || x.State == "revoked").OrderBy(x => x.Until).Take(100).ToListAsync(stoppingToken);
                foreach (var item in expired)
                {
                    files.Remove(item.Id, item.Kind == "pdf" ? "pdf" : "zip");
                    db.Publications.Remove(item);
                }
                await db.SaveChangesAsync(stoppingToken);
                await sp.GetRequiredService<Reminders>().Run(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Maintenance failed with {Failure}", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
