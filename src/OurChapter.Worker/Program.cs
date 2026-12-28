using Microsoft.Extensions.Hosting;
using OurChapter.Infrastructure;

await WorkerHost.Create(args).RunAsync();

public static class WorkerHost
{
    public static IHost Create(string[] args)
    {
        var builder = BackendConfiguration.CreateHostBuilder(args);
        builder.Services.AddBackend(builder.Configuration, worker: true);
        return builder.Build();
    }
}
