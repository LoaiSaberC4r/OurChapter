using OurChapter.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OurChapter.Infrastructure.Email;

internal sealed partial class EmailOutboxBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<EmailOutboxOptions> options,
    WorkerOptions workerOptions,
    ILogger<EmailOutboxBackgroundService> logger)
    : BackgroundService
{
    private readonly EmailOutboxOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        var minSeconds = _options.PollingIntervalSeconds;
        var maxSeconds = Math.Max(minSeconds, workerOptions.EffectiveEmailIdleMaxPollSeconds);
        var currentIdleSeconds = minSeconds;

        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = 0;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                processed = await scope.ServiceProvider
                    .GetRequiredService<EmailOutboxProcessor>()
                    .ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                ProcessorFailed(logger, exception.GetType().Name);
            }

            TimeSpan delay;
            if (processed >= _options.BatchSize)
            {
                currentIdleSeconds = minSeconds;
                delay = TimeSpan.FromMilliseconds(250);
            }
            else if (processed > 0)
            {
                currentIdleSeconds = minSeconds;
                delay = TimeSpan.FromSeconds(minSeconds);
            }
            else
            {
                delay = TimeSpan.FromSeconds(currentIdleSeconds);
                currentIdleSeconds = Math.Min(maxSeconds, currentIdleSeconds * 2);
            }

            await Task.Delay(delay, stoppingToken);
        }
    }

    [LoggerMessage(
        EventId = 4320,
        Level = LogLevel.Error,
        Message = "Email outbox processing cycle failed with {ExceptionType}.")]
    private static partial void ProcessorFailed(ILogger logger, string exceptionType);
}
