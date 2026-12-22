using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure;
await WorkerHost.Create(args).RunAsync();

public static class WorkerHost
{
    public static IHost Create(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddBackend(builder.Configuration, worker: true).AddHostedService<Worker>();
        return builder.Build();
    }
}

internal sealed class Worker(IServiceScopeFactory scopes, ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Worker started");
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    if (await scope.ServiceProvider.GetRequiredService<JobPump>().Once(stoppingToken)) continue;
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError("Worker cycle failed with {Type}", ex.GetType().Name);
                }
                await Task.Delay(1500, stoppingToken);
            }
        }
        finally { logger.LogInformation("Worker stopped"); }
    }
}
