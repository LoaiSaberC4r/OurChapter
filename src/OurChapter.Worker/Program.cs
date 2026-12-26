using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using OurChapter.Infrastructure;

await WorkerHost.Create(args).RunAsync();

public static class WorkerHost
{
    public static IHost Create(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        var externalConfigPath = Environment.GetEnvironmentVariable("OURCHAPTER_CONFIG_FILE")
            ?? builder.Configuration["Configuration:ExternalFile"];
        if (!string.IsNullOrWhiteSpace(externalConfigPath))
        {
            var resolvedExternal = Path.GetFullPath(externalConfigPath.Trim());
            if (!File.Exists(resolvedExternal))
                throw new InvalidOperationException("Configured external configuration file does not exist.");
            builder.Configuration.AddJsonFile(resolvedExternal, optional: false, reloadOnChange: false);
            builder.Configuration.AddEnvironmentVariables();
        }
        builder.Services.AddBackend(builder.Configuration, worker: true);
        return builder.Build();
    }
}
