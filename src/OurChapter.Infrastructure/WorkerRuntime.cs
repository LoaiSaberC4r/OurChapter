using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure;

internal sealed class WorkerServicesMarker;

internal sealed class JobWorkerService(
    IServiceScopeFactory scopes,
    WorkerOptions options,
    HeavyWorkCoordinator heavy,
    ILogger<JobWorkerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Background worker started in {Mode} mode ({Profile} profile)", options.Mode, options.Profile);
        await Task.WhenAll(Pump(false, stoppingToken), Pump(true, stoppingToken));
    }

    private async Task Pump(bool lightweightOnly, CancellationToken stoppingToken)
    {
        var minDelay = options.EffectiveMinPollIntervalMs;
        var maxDelay = options.EffectiveMaxPollIntervalMs;
        var currentDelay = minDelay;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Avoid extra idle queries. Give short notification work an independent
                // scope while the primary loop is inside a long render or transcode.
                if (lightweightOnly && !heavy.Active)
                {
                    await Task.Delay(Math.Min(maxDelay, 2000), stoppingToken);
                    continue;
                }
                var processed = false;
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    processed = await scope.ServiceProvider.GetRequiredService<JobPump>().Once(stoppingToken, lightweightOnly);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError("Worker cycle failed with {Type}", ex.GetType().Name);
                }

                if (processed)
                {
                    currentDelay = minDelay;
                    continue;
                }

                await Task.Delay(currentDelay, stoppingToken);
                currentDelay = Math.Min(maxDelay, currentDelay * 2);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            if (!lightweightOnly) logger.LogInformation("Background worker stopped");
        }
    }
}
