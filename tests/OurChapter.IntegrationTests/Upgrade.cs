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
        await db.GetService<IMigrator>().MigrateAsync("20261222094248_BookRedoTrail", Ct);
        var user = new Account { Id = Guid.NewGuid(), UserName = "legacy", NormalizedUserName = "LEGACY" };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var photo = Guid.NewGuid();
        var memory = Guid.NewGuid();
        var action = $"shared.{space:N}.memory.created";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT media.Assets(Id,UserId,SpaceId,Scope,Mime,Kind,Size,Received,State,Created,Width,Height,Version,Voice)
            VALUES({photo},{user.Id},{space},N'shared',N'image/jpeg',N'photo',1,1,N'ready',SYSUTCDATETIME(),10,10,1,0);
            INSERT memories.Memories(Id,Title,[Date],[Primary],Tags,Links,Extras,Version,SpaceId)
            VALUES({memory},N'legacy','20200229',{photo},N'["أَمَل","امل","Trip"]',N'[]',N'[]',3,{space});
            INSERT governance.Audit(Id,UserId,Target,Action,[At]) VALUES(NEWID(),{user.Id},{memory},{action},SYSUTCDATETIME());
            """, Ct);
        await db.Database.MigrateAsync(Ct);
        Assert.Equal(2, await db.MemoryTags.CountAsync(l => l.SpaceId == space && l.MemoryId == memory, Ct));
        Assert.Equal(3, (await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).SingleAsync(m => m.Id == memory, Ct)).Tags.Length);
        Assert.True(await db.Audits.AnyAsync(x => x.SpaceId == space && x.Target == memory && x.ResourceType == "memory", Ct));
        var preserved = await db.Spaces.SingleAsync(s => s.Id == space, Ct);
        Assert.Equal("اختبار", preserved.Name);
        Assert.Equal(new DateOnly(2020, 2, 29), preserved.Since);
        Assert.Equal(2, preserved.Version);
        Assert.Null(preserved.Wedding);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
