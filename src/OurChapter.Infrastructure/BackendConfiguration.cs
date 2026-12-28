using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Hosting;

namespace OurChapter.Infrastructure;

public static class BackendConfiguration
{
    private const string LocalFile = "appsettings.Development.local.json";

    // Generic Host (Worker and EF) should honor the same environment names as WebApplication.
    public static HostApplicationBuilder CreateHostBuilder(string[] args)
    {
        var initial = new ConfigurationManager();
        initial.AddEnvironmentVariables("ASPNETCORE_");
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Configuration = initial, Args = args });
        builder.AddBackendConfiguration();
        return builder;
    }

    public static void AddBackendConfiguration(this IHostApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var host = builder.Environment;
        var development = host.IsDevelopment();
        var root = development ? SolutionRoot(host.ContentRootPath) : null;
        var defaults = root == null ? AppContext.BaseDirectory : Path.Combine(root, "src", "OurChapter.Api");

        // Keep the host's own providers, including command line and test overrides, in place.
        // Worker and EF may have a different content root from the API.
        if (!Path.TrimEndingDirectorySeparator(defaults).Equals(Path.TrimEndingDirectorySeparator(host.ContentRootPath), StringComparison.OrdinalIgnoreCase))
        {
            var shared = new ConfigurationBuilder().AddJsonFile(Path.Combine(defaults, "appsettings.json"), true, false)
                .AddJsonFile(Path.Combine(defaults, $"appsettings.{host.EnvironmentName}.json"), true, false);
            var index = config.Sources.TakeWhile(s => s is not JsonConfigurationSource && !IsEnvironment(s)).Count();
            foreach (var source in shared.Sources) config.Sources.Insert(index++, source);
        }

        var insertion = config.Sources.TakeWhile(s => !IsEnvironment(s)).Count();
        if (development)
        {
            if (host.ApplicationName != "OurChapter.Api")
                foreach (var source in new ConfigurationBuilder().AddUserSecrets("OurChapter.Api").Sources)
                    config.Sources.Insert(insertion++, source);
            if (root != null && File.Exists(Path.Combine(root, LocalFile)))
                InsertPrivate(Path.Combine(root, LocalFile));
        }

        var external = Environment.GetEnvironmentVariable("OURCHAPTER_CONFIG_FILE") ?? config["Configuration:ExternalFile"];
        if (external != null)
        {
            if (string.IsNullOrWhiteSpace(external) || !File.Exists(external))
                throw new InvalidOperationException("Configured external configuration file does not exist.");
            if (!development && Path.GetFileName(external).StartsWith("appsettings.Development.", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Development configuration requires the Development environment.");
            InsertPrivate(Path.GetFullPath(external));
        }

        if (development && string.IsNullOrEmpty(config.GetConnectionString("Database")) &&
            config["LocalDocker:SqlSaPassword"] is { Length: > 0 } password)
        {
            var sql = new SqlConnectionStringBuilder
            {
                DataSource = config["LocalDocker:Server"] ?? "localhost,14333",
                InitialCatalog = config["LocalDocker:Database"] ?? "OurChapterDev",
                UserID = "sa", Password = password, Encrypt = SqlConnectionEncryptOption.Optional
            };
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Database"] = sql.ConnectionString });
        }

        static bool IsEnvironment(IConfigurationSource source) =>
            source is EnvironmentVariablesConfigurationSource { Prefix: null or "" };

        void InsertPrivate(string file)
        {
            try
            {
                var source = new ConfigurationBuilder().AddJsonFile(file, optional: false, reloadOnChange: false).Sources.Single();
                config.Sources.Insert(insertion++, source);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidDataException)
            {
                throw new InvalidOperationException("Cannot read private configuration. Check file access and JSON syntax.");
            }
        }
    }

    private static string? SolutionRoot(string contentRoot)
    {
        // Solution, src/<project>, or src/<project>/bin/<configuration>/<tfm>.
        foreach (var candidate in new[] { contentRoot, Path.Combine(contentRoot, "../.."), Path.Combine(AppContext.BaseDirectory, "../../../../..") })
            if (File.Exists(Path.Combine(candidate, "OurChapter.sln"))) return Path.GetFullPath(candidate);
        return null;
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
