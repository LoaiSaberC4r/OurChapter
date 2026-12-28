using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OurChapter.Infrastructure;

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
        File.WriteAllText(Path.Join(root.FullName, "OurChapter.sln"), "");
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
        builder.AddBackendConfiguration();
        return builder.Configuration;
    }

    [Fact]
    public void PrivateFileIsDevelopmentOnlyAndHostOverridesWin()
    {
        Json("appsettings.json", """{"OcTest":{"Shared":1,"Development":1}}""");
        Json("appsettings.Development.json", """{"OcTest":{"Development":2,"Local":2}}""");
        var local = Json("appsettings.Development.local.json", """{"OcTest":{"Local":3,"External":3}}""");
        var external = Json("private.json", """{"OcTest":{"External":4,"Env":4}}""");
        Environment.SetEnvironmentVariable("OcTest__Env", "5");
        using var dev = Load("Development", "--Configuration:ExternalFile", external);
        Assert.Equal("1", dev["OcTest:Shared"]);
        Assert.Equal("2", dev["OcTest:Development"]);
        Assert.Equal("3", dev["OcTest:Local"]);
        Assert.Equal("4", dev["OcTest:External"]);
        Assert.Equal("5", dev["OcTest:Env"]);
        Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", external);
        using var prod = Load("Production", "--OcTest:Env", "6");
        Assert.Null(prod["OcTest:Local"]);
        Assert.Equal("4", prod["OcTest:External"]);
        Assert.Equal("6", prod["OcTest:Env"]);
        Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", local);
        Assert.Throws<InvalidOperationException>(() => Load("Production"));
    }

    [Fact]
    public void MissingOrInvalidFilesFailWithoutPrintingContents()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load("Development", "--Configuration:ExternalFile", Path.Join(root.FullName, "missing.json")));
        Assert.Contains("does not exist", ex.Message);
        Json("appsettings.Development.local.json", """{"key":"redaction-probe",oops}""");
        ex = Assert.Throws<InvalidOperationException>(() => Load("Development"));
        Assert.DoesNotContain("redaction-probe", ex.ToString());
    }

    [Fact]
    public void OnlyDevelopmentDerivesAnEscapedLoginAndExplicitDatabaseWins()
    {
        const string native = @"Server=.\SQLEXPRESS;Database=Independent;Integrated Security=True";
        Json("appsettings.Development.local.json", """{"LocalDocker":{"SqlSaPassword":" test;=\" $! "}}""");
        using var derived = Load("Development");
        var sql = new SqlConnectionStringBuilder(derived.GetConnectionString("Database"));
        Assert.Equal("localhost,14333", sql.DataSource);
        Assert.Equal("OurChapterDev", sql.InitialCatalog);
        Assert.True(sql.Password == " test;=\" $! ");
        using var configured = Load("Development", "--ConnectionStrings:Database", native);
        Assert.Equal(native, configured.GetConnectionString("Database"));
        using var production = Load("Production", "--LocalDocker:SqlSaPassword", "unused");
        Assert.Null(production.GetConnectionString("Database"));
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
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", previous);
        Environment.SetEnvironmentVariable("OcTest__Env", previousProbe);
        root.Delete(true);
    }
}
