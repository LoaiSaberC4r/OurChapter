using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Infrastructure.Persistence;
using Testcontainers.MsSql;
using System.Security.Cryptography;

namespace OurChapter.IntegrationTests;

public sealed class SqlFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private sealed class CountCommands : DbCommandInterceptor
    {
        internal long Count;
        internal Action<SqlCommand>? Observe;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command is SqlCommand sql && sql.CommandText.Contains("Score", StringComparison.Ordinal))
                Observe?.Invoke(sql);
            return ValueTask.FromResult(result);
        }
        public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
        {
            Interlocked.Increment(ref Count);
            return result;
        }
    }
    private readonly CountCommands commands = new();
    internal long Commands => Interlocked.Read(ref commands.Count);
    internal Action<SqlCommand>? ObserveSearch { set => commands.Observe = value; }
    private readonly MsSqlContainer? sql;
    private readonly string? externalConnection;
    private readonly string databaseName = "OurChapterTests";
    private readonly string scratch = Directory.CreateTempSubdirectory("oc-sql-check-").FullName;
    public SqlFixture()
    {
        var external = Environment.GetEnvironmentVariable("OC_SQL_CONNECTION");
        if (!string.IsNullOrWhiteSpace(external))
        {
            databaseName = "OC_IntTest_" + Guid.NewGuid().ToString("N");
            externalConnection = new SqlConnectionStringBuilder(external) { InitialCatalog = databaseName }.ConnectionString;
            return;
        }
        // Backup verification also starts an isolated server. Keep SQL buffer
        // pools bounded when both servers share Docker with Chromium.
        var builder = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithEnvironment("MSSQL_MEMORY_LIMIT_MB", "2048");
        if (Environment.GetEnvironmentVariable("OC_BACKUP_CHECK") == "1")
        {
            var exchange = Directory.CreateDirectory(Path.Combine(scratch, "work")).FullName;
            if (OperatingSystem.IsLinux())
            {
                // Only the disposable SQL UID needs access. Inherit the ACL on
                // lease subdirectories. Never mount the key ring or sealed sets.
                var acl = new System.Diagnostics.ProcessStartInfo("setfacl") { UseShellExecute = false };
                acl.ArgumentList.Add("-m");
                acl.ArgumentList.Add("u:10001:rwx,d:u:10001:rwx,d:u:" + Environment.UserName + ":rwx");
                acl.ArgumentList.Add(exchange);
                using var grant = System.Diagnostics.Process.Start(acl)!;
                grant.WaitForExit();
                if (grant.ExitCode != 0) throw new InvalidOperationException("Cannot grant disposable SQL access to backup exchange.");
            }
            builder = builder.WithBindMount(exchange, "/oc-exchange");
        }
        sql = builder.Build();
    }
    private readonly string signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public string Root { get; } = Directory.CreateTempSubdirectory("oc-").FullName;
    private string DatabaseConnectionString => externalConnection ??
        new SqlConnectionStringBuilder(sql!.GetConnectionString()) { InitialCatalog = databaseName }.ConnectionString;
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureServices(s => s.AddDbContext<OurChapterDbContext>(o => o.AddInterceptors(commands)));
        builder.UseSetting("ConnectionStrings:Database", DatabaseConnectionString);
        builder.UseSetting("Security:SigningKey", signingKey);
        builder.UseSetting("Storage:Root", Root);
        builder.UseSetting("Keys:Path", Path.Combine(scratch, "app-keys"));
        builder.UseSetting("Keys:CertificatePath", "");
        builder.UseSetting("Tools:FfmpegPath", "ffmpeg");
        builder.UseSetting("Tools:FfprobePath", "ffprobe");
        builder.UseSetting("Tools:ChromiumPath", "");
        builder.UseSetting("Tools:WorkingDirectory", Path.Combine(scratch, "tmp"));
        builder.UseSetting("Worker:Mode", "Disabled");
        builder.UseSetting("EmailOutbox:Enabled", "false");
        builder.UseSetting("DatabaseInitialization:ApplySeedingOnStartup", "false");
        builder.UseSetting("Smtp:User", "");
        builder.UseSetting("Backup:Root", Path.Combine(scratch, "sets"));
        builder.UseSetting("Backup:Exchange", Path.Combine(scratch, "work"));
        builder.UseSetting("Backup:SqlExchange", "/oc-exchange");
        builder.UseSetting("Backup:Keys", Path.Combine(scratch, "keys"));
        builder.UseSetting("PublicOrigin", "https://example.test");
        builder.UseSetting("Rendering:Browser", Environment.GetEnvironmentVariable("OC_BROWSER"));
    }
    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        if (sql != null) await sql.StartAsync(ct);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        await db.Database.MigrateAsync(ct);
    }
    public override async ValueTask DisposeAsync()
    {
        if (externalConnection != null)
        {
            try
            {
                await using var scope = Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                if (db.Database.GetDbConnection().Database == databaseName)
                    await db.Database.EnsureDeletedAsync();
            }
            catch { }
        }
        await base.DisposeAsync();
        if (sql != null) await sql.DisposeAsync();
        Directory.Delete(Root, true);
        Directory.Delete(scratch, true);
    }
    public async Task<string> LastMessage(string email)
    {
        using var scope = Services.CreateScope();
        var sp = scope.ServiceProvider;
        var item = await sp.GetRequiredService<OurChapterDbContext>().EmailOutboxMessages.Where(x => x.RecipientEmail == email)
            .OrderByDescending(x => x.CreatedOnUtc).FirstAsync(TestContext.Current.CancellationToken);
        return Infrastructure.Email.Envelope.For(sp.GetRequiredService<IDataProtectionProvider>(), item.IdempotencyKey, item.RecipientEmail).Unprotect(item.TextBody!);
    }
}
