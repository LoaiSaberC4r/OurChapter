using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Infrastructure.Persistence;

namespace OurChapter.IntegrationTests;

// Both services receive only the SQL Testcontainer's connection.
public sealed partial class Flows
{
    [Fact]
    public async Task ComposeHostsUseDisposableSql()
    {
        var project = Environment.GetEnvironmentVariable("OC_TEST_COMPOSE_PROJECT");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(project), "Set OC_TEST_COMPOSE_PROJECT after building the development images");
        using var scope = app.Services.CreateScope();
        var current = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var connection = new SqlConnectionStringBuilder(current.Database.GetConnectionString());
        connection.InitialCatalog = "Compose_" + Guid.NewGuid().ToString("N");
        await using var db = new OurChapterDbContext(new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(connection.ConnectionString).Options);
        await db.Database.MigrateAsync(Ct);
        connection.DataSource = "host.docker.internal," + connection.DataSource.Split(',').Last();
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "OurChapter.sln"))) root = root.Parent;
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var started = new List<string>();
        async Task<string> Docker(params string[] args)
        {
            var start = new ProcessStartInfo("docker") { WorkingDirectory = root.FullName, RedirectStandardOutput = true,
                RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            start.Environment["ConnectionStrings__Database"] = connection.ConnectionString;
            start.Environment["MSSQL_SA_PASSWORD"] = connection.Password;
            start.Environment["Security__SigningKey"] = key;
            start.Environment["EmailOutbox__Enabled"] = "false";
            start.Environment["DatabaseInitialization__ApplySeedingOnStartup"] = "false";
            start.Environment["COMPOSE_DISABLE_ENV_FILE"] = "1";
            start.Environment["WORKER_MODE"] = "Standalone";
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(CancellationToken.None);
            await errors;
            Assert.Equal(0, process.ExitCode);
            return (await output).Trim();
        }
        async Task<string> Run(string service)
        {
            string[] publish = service == "api" ? ["-p", "127.0.0.1::8080"] : [];
            string[] files = OperatingSystem.IsLinux() ? ["-f", "docker-compose.yml", "-f", "deploy/compose.test.yml"] : [];
            var id = await Docker(["compose", .. files, "-p", project!, "run", "--rm", "-d", "--no-deps", "-e", "ConnectionStrings__Database", "-e", "DatabaseInitialization__ApplySeedingOnStartup=false", .. publish, service]);
            Assert.Matches("^[0-9a-f]{64}$", id);
            started.Add(id);
            return id;
        }
        try
        {
            var api = await Run("api");
            var worker = await Run("worker");
            var endpoint = await Docker("port", api, "8080/tcp");
            Assert.StartsWith("127.0.0.1:", endpoint);
            using var client = new HttpClient { BaseAddress = new Uri("http://" + endpoint), Timeout = TimeSpan.FromSeconds(10) };
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            startup.CancelAfter(TimeSpan.FromSeconds(90));
            while (true)
            {
                try
                {
                    using var probe = await client.GetAsync("/health/live", startup.Token);
                    if (probe.IsSuccessStatusCode) break;
                }
                catch (HttpRequestException) { }
                catch (OperationCanceledException) when (!startup.IsCancellationRequested) { }
                Assert.Equal("true", await Docker("inspect", "-f", "{{.State.Running}}", api));
                await Task.Delay(500, startup.Token);
            }
            foreach (var route in new[] { "/health/live", "/health/ready", "/openapi/v1.json" })
                (await client.GetAsync(route, Ct)).EnsureSuccessStatusCode();
            Assert.Equal("true", await Docker("inspect", "-f", "{{.State.Running}}", worker));
        }
        finally
        {
            foreach (var id in started) await Docker("stop", id);
        }
    }
}
