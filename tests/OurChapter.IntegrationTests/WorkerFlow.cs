extern alias worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task WorkerStartsAndStops()
    {
        var configuration = app.Services.GetRequiredService<IConfiguration>();
        using var host = worker::WorkerHost.Create([
            "--ConnectionStrings:Database",configuration.GetConnectionString("Database")!,
            "--Storage:Root",app.Root,"--EmailOutbox:Enabled","false","--environment","Development"]);
        await host.StartAsync(Ct);
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        Assert.True(lifetime.ApplicationStarted.IsCancellationRequested);
        await host.StopAsync(Ct);
        Assert.True(lifetime.ApplicationStopped.IsCancellationRequested);
    }
}
