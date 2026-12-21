using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Infrastructure.Persistence;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task PushConsentDatabaseCanUpgradeWithoutLosingExistingSpace()
    {
        using var scope = app.Services.CreateScope();
        var current = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var sql = new SqlConnectionStringBuilder(current.Database.GetConnectionString()) { InitialCatalog = "Upgrade_" + Guid.NewGuid().ToString("N") };
        await using var db = new OurChapterDbContext(new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(sql.ConnectionString).Options);
        await db.GetService<IMigrator>().MigrateAsync("20261221144900_PushConsent", Ct);
        var space = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO couple.Spaces(Id,Name,PhotoId,Since,Active,Restricted,Version) VALUES({space}, N'اختبار',NEWID(),'20200229',0,0,2)", Ct);
        await db.Database.MigrateAsync(Ct);
        var preserved = await db.Spaces.SingleAsync(s => s.Id == space, Ct);
        Assert.Equal("اختبار", preserved.Name);
        Assert.Equal(new DateOnly(2020, 2, 29), preserved.Since);
        Assert.Equal(2, preserved.Version);
        Assert.Null(preserved.Wedding);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
