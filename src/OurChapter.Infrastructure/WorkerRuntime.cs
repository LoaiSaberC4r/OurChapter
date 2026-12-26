using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure;

internal sealed class WorkerServicesMarker;

internal sealed class JobWorkerService(
    IServiceScopeFactory scopes,
    WorkerOptions options,
    ILogger<JobWorkerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Background worker started in {Mode} mode ({Profile} profile)", options.Mode, options.Profile);
        var minDelay = options.EffectiveMinPollIntervalMs;
        var maxDelay = options.EffectiveMaxPollIntervalMs;
        var currentDelay = minDelay;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var processed = false;
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    processed = await scope.ServiceProvider.GetRequiredService<JobPump>().Once(stoppingToken);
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
            logger.LogInformation("Background worker stopped");
        }
    }
}
