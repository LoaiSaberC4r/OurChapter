using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;

namespace OurChapter.Infrastructure;

public static class BackendConfiguration
{
    // EF and Worker start in different project directories. Published hosts use their own output.
    public static HostApplicationBuilder CreateHostBuilder(string[] args)
    {
        var root = File.Exists("OurChapter.sln") ? Path.Combine("src", "OurChapter.Api")
            : File.Exists("OurChapter.Infrastructure.csproj") || File.Exists("OurChapter.Worker.csproj")
                ? Path.Combine("..", "OurChapter.Api")
                : File.Exists("OurChapter.Api.csproj") ? Directory.GetCurrentDirectory() : AppContext.BaseDirectory;

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args, ContentRootPath = Path.GetFullPath(root)
        });
        builder.Configuration.AddExternalFile(args);
        return builder;
    }

    // Optional MonsterASP.NET override. Normal development uses the framework's default providers.
    public static void AddExternalFile(this IConfigurationManager config, string[] args)
    {
        var file = Environment.GetEnvironmentVariable("OURCHAPTER_CONFIG_FILE") ?? config["Configuration:ExternalFile"];
        if (file is null) return;
        if (!File.Exists(file))
            throw new InvalidOperationException("Configured external configuration file does not exist.");

        try
        {
            config.AddJsonFile(Path.GetFullPath(file), optional: false, reloadOnChange: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidDataException)
        {
            throw new InvalidOperationException("Cannot read external configuration. Check file access and JSON syntax.");
        }
        config.AddEnvironmentVariables().AddCommandLine(args);
    }

    public static string RequireDatabase(string? value)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                var sql = new SqlConnectionStringBuilder(value);
                if (!string.IsNullOrWhiteSpace(sql.DataSource) && !string.IsNullOrWhiteSpace(sql.InitialCatalog)) return value;
            }
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException) { }
        throw new InvalidOperationException("Set ConnectionStrings:Database with an explicit SQL Server and database.");
    }
}
