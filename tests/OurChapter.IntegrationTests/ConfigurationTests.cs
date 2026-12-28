using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Persistence;

namespace OurChapter.IntegrationTests;

[CollectionDefinition(nameof(ConfigurationTests), DisableParallelization = true)]
public sealed class ConfigurationCollection;

[Collection(nameof(ConfigurationTests))]
public sealed class ConfigurationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("oc-config-");
    private readonly string? previous = Environment.GetEnvironmentVariable("OURCHAPTER_CONFIG_FILE");
    private readonly string? previousProbe = Environment.GetEnvironmentVariable("OcTest__Env");

    public ConfigurationTests()
    {
        Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", null);
    }

    private string Json(string file, string json)
    {
        var path = Path.Combine(root.FullName, file);
        File.WriteAllText(path, json);
        return path;
    }

    private ConfigurationManager Load(string environment, params string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = root.FullName, EnvironmentName = environment, Args = args, ApplicationName = "OurChapter.IntegrationTests"
        });
        builder.Configuration.AddExternalFile(args);
        return builder.Configuration;
    }

    [Fact]
    public void AppsettingsIsSufficientAndExplicitOverridesWin()
    {
        Json("appsettings.json", """{"OcTest":{"Shared":1,"External":2}}""");
        using var standalone = Load("Development");
        Assert.Equal("1", standalone["OcTest:Shared"]);
        Assert.Equal("2", standalone["OcTest:External"]);
        var external = Json("private.json", """{"OcTest":{"External":4,"Env":4}}""");
        Environment.SetEnvironmentVariable("OcTest__Env", "5");
        using var dev = Load("Development", "--Configuration:ExternalFile", external);
        Assert.Equal("1", dev["OcTest:Shared"]);
        Assert.Equal("4", dev["OcTest:External"]);
        Assert.Equal("5", dev["OcTest:Env"]);
        Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", external);
        using var prod = Load("Production", "--OcTest:Env", "6");
        Assert.Equal("4", prod["OcTest:External"]);
        Assert.Equal("6", prod["OcTest:Env"]);
    }

    [Fact]
    public void MissingOrInvalidFilesFailWithoutPrintingContents()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load("Development", "--Configuration:ExternalFile", Path.Join(root.FullName, "missing.json")));
        Assert.Contains("does not exist", ex.Message);
        var file = Json("external.json", """{"key":"redaction-probe",oops}""");
        ex = Assert.Throws<InvalidOperationException>(() => Load("Development", "--Configuration:ExternalFile", file));
        Assert.DoesNotContain("redaction-probe", ex.ToString());
    }

    [Fact]
    public void WorkerAndDesignTimeReadApiSettingsFromTheSolutionAndProjectDirectories()
    {
        var original = Directory.GetCurrentDirectory();
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Database");
        try
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__Database", null);
            File.WriteAllText(Path.Join(root.FullName, "OurChapter.sln"), "");
            var api = root.CreateSubdirectory("src/OurChapter.Api");
            var worker = root.CreateSubdirectory("src/OurChapter.Worker");
            var infrastructure = root.CreateSubdirectory("src/OurChapter.Infrastructure");
            foreach (var project in new[] { api, worker, infrastructure })
                File.WriteAllText(Path.Join(project.FullName, project.Name + ".csproj"), "");
            const string database = "Server=offline.invalid;Database=Shared;Integrated Security=True";
            File.WriteAllText(Path.Join(api.FullName, "appsettings.json"),
                $$"""{"ConnectionStrings": { "Database": "{{database}}" } }""");

            foreach (var directory in new[] { root, api, worker, infrastructure })
            {
                Directory.SetCurrentDirectory(directory.FullName);
                using var settings = BackendConfiguration.CreateHostBuilder([]).Configuration;
                Assert.True(settings.GetConnectionString("Database") == database);
                using var context = new DesignFactory().CreateDbContext([]);
                var sql = context.Database.GetDbConnection();
                Assert.Equal("offline.invalid", sql.DataSource);
                Assert.Equal("Shared", sql.Database);
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
            Environment.SetEnvironmentVariable("ConnectionStrings__Database", connection);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("Server=localhost")]
    [InlineData("redaction-probe=invalid")]
    public void MissingOrInvalidDatabaseDoesNotFallBack(string? connection)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => BackendConfiguration.RequireDatabase(connection));
        Assert.Contains("ConnectionStrings:Database", ex.Message);
        Assert.DoesNotContain("redaction-probe", ex.ToString());
    }

    [Theory]
    [InlineData("Embedded", false, 1)]
    [InlineData("Embedded", true, 0)]
    [InlineData("Standalone", false, 0)]
    [InlineData("Standalone", true, 1)]
    [InlineData("Disabled", false, 0)]
    [InlineData("Disabled", true, 0)]
    public void OnlySelectedHostSchedulesWork(string mode, bool worker, int expected)
    {
        using var config = new ConfigurationManager
        {
            ["Worker:Mode"] = mode,
            ["ConnectionStrings:Database"] = "Server=offline.invalid;Database=RegistrationOnly;Integrated Security=True"
        };
        var services = new ServiceCollection().AddBackend(config, worker);
        foreach (var name in new[] { "JobWorkerService", "EmailOutboxBackgroundService", "Housekeeping" })
            Assert.Equal(expected, services.Count(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType?.Name == name));

        var hosted = services.Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType?.Name).ToList();
        Assert.Equal(worker ? 0 : 1, hosted.Count(n => n == "DatabaseInitializationHostedService"));
        if (!worker && expected == 1)
        {
            Assert.True(hosted.IndexOf("DatabaseInitializationHostedService") < hosted.IndexOf("JobWorkerService"));
            Assert.True(hosted.IndexOf("DatabaseInitializationHostedService") < hosted.IndexOf("EmailOutboxBackgroundService"));
            Assert.True(hosted.IndexOf("DatabaseInitializationHostedService") < hosted.IndexOf("Housekeeping"));
        }
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", previous);
        Environment.SetEnvironmentVariable("OcTest__Env", previousProbe);
        root.Delete(true);
    }
}
