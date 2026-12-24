using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Infrastructure.Persistence;
using Testcontainers.MsSql;
using System.Security.Cryptography;

namespace OurChapter.IntegrationTests;

public sealed class SqlFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer sql;
    private readonly string scratch = Directory.CreateTempSubdirectory("oc-sql-check-").FullName;
    public SqlFixture()
    {
        var builder = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest");
        if (Environment.GetEnvironmentVariable("OC_BACKUP_CHECK") == "1")
            builder = builder.WithBindMount(scratch, "/oc-exchange");
        sql = builder.Build();
    }
    private readonly string signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public string Root { get; } = Directory.CreateTempSubdirectory("oc-").FullName;
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Database", new SqlConnectionStringBuilder(sql.GetConnectionString()) { InitialCatalog = "OurChapterTests" }.ConnectionString);
        builder.UseSetting("Security:SigningKey", signingKey);
        builder.UseSetting("Storage:Root", Root);
        builder.UseSetting("Backup:Root", Path.Combine(scratch, "sets"));
        builder.UseSetting("Backup:Exchange", Path.Combine(scratch, "work"));
        builder.UseSetting("Backup:SqlExchange", "/oc-exchange/work");
        builder.UseSetting("Backup:Keys", Path.Combine(scratch, "keys"));
        builder.UseSetting("PublicOrigin", "https://example.test");
        builder.UseSetting("Scanner:Host", Environment.GetEnvironmentVariable("OC_SCANNER"));
        builder.UseSetting("Rendering:Browser", Environment.GetEnvironmentVariable("OC_BROWSER"));
    }
    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await sql.StartAsync(ct);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        await db.Database.MigrateAsync(ct);
    }
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await sql.DisposeAsync();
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
