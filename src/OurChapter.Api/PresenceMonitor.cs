using Microsoft.EntityFrameworkCore;
using OurChapter.Infrastructure.Persistence;
namespace OurChapter.Api;

internal sealed class PresenceMonitor(Presence presence, IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<PresenceMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2), clock);
        var cleanup = clock.GetUtcNow().AddMinutes(1);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (clock.GetUtcNow() >= cleanup)
                {
                    var now = clock.GetUtcNow();
                    await scope.ServiceProvider.GetRequiredService<OurChapterDbContext>().Set<LiveMember>()
                        .Where(x => x.Expires <= now).ExecuteDeleteAsync(stoppingToken);
                    cleanup = now.AddMinutes(1);
                }
                foreach (var (client, subscription) in presence.Active)
                    await scope.ServiceProvider.GetRequiredService<LiveChanges>().Poll(client, subscription, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Presence refresh failed with {Failure}", ex.GetType().Name);
            }
        }
    }
}
