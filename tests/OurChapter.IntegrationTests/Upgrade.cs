using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Domain;
using System.Text.RegularExpressions;
using OurChapter.Infrastructure.Persistence;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task IdempotentScriptCreatesAndReappliesCleanly()
    {
        using var scope = app.Services.CreateScope();
        var current = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var sql = new SqlConnectionStringBuilder(current.Database.GetConnectionString()) { InitialCatalog = "Script_" + Guid.NewGuid().ToString("N") };
        await using var db = new OurChapterDbContext(new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(sql.ConnectionString).Options);
        await db.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalDatabaseCreator>().CreateAsync(Ct);
        var script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        await using var connection = new SqlConnection(sql.ConnectionString);
        await connection.OpenAsync(Ct);
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (var batch in Regex.Split(script, @"(?im)^GO\s*$").Where(b => !string.IsNullOrWhiteSpace(b)))
            {
                using var cmd = new SqlCommand(batch, connection);
                await cmd.ExecuteNonQueryAsync(Ct);
            }
            Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(Ct));
        }
        using var check = new SqlCommand("DBCC CHECKCONSTRAINTS WITH ALL_CONSTRAINTS", connection);
        await using var reader = await check.ExecuteReaderAsync(Ct);
        do { Assert.False(await reader.ReadAsync(Ct)); } while (await reader.NextResultAsync(Ct));
    }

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
        var userId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [identity].[AspNetUsers]
                (Id, DisplayName, Language, Zone, Suspended, ErasureRequested, NotifyEmail, UserName, NormalizedUserName, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, Muted)
            VALUES
                ({userId}, N'', N'en', N'UTC', 0, 0, 0, N'legacy', N'LEGACY', 0, 0, 0, 0, 0, N'[]')
            """, Ct);
        var photo = Guid.NewGuid();
        var memory = Guid.NewGuid();
        var action = $"shared.{space:N}.memory.created";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT media.Assets(Id,UserId,SpaceId,Scope,Mime,Kind,Size,Received,State,Created,Width,Height,Version,Voice)
            VALUES({photo},{userId},{space},N'shared',N'image/jpeg',N'photo',1,1,N'ready',SYSUTCDATETIME(),10,10,1,0);
            INSERT memories.Memories(Id,Title,[Date],[Primary],Tags,Links,Extras,Version,SpaceId)
            VALUES({memory},N'legacy','20200229',{photo},N'["أَمَل","امل","Trip"]',N'[]',N'[]',3,{space});
            INSERT governance.Audit(Id,UserId,Target,Action,[At]) VALUES(NEWID(),{userId},{memory},{action},SYSUTCDATETIME());
            """, Ct);
        await db.GetService<IMigrator>().MigrateAsync("20261222130840_SearchProjection", Ct);
        var book = Guid.NewGuid();
        var snapshot = new Design("Legacy", [new Canvas(Guid.NewGuid(), 800, 800, [
            new(Guid.NewGuid(), "text", 0, 0, 100, 100, 0, Text: "أَمَل"),
            new(Guid.NewGuid(), "note", 0, 0, 100, 100, 1, Text: "secret")], Chapter: "Chapter")]).Snapshot();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT books.Books(Id,SpaceId,Title,Snapshot,Final,[Cursor],Version)
                VALUES({book},{space},N'Legacy',{snapshot},0,1,1);
            INSERT books.Revisions(BookId,SpaceId,Number,Author,Operation,Snapshot,Action)
                VALUES({book},{space},1,{userId},NEWID(),{snapshot},N'draft');
            """, Ct);
        await db.Database.MigrateAsync(Ct);
        var upgradedUser = await db.Users.SingleAsync(u => u.Id == userId, Ct);
        Assert.Null(upgradedUser.AvatarMediaId);
        var lines = await db.Database.SqlQuery<string>($"SELECT SearchKey AS Value FROM books.SearchLines WHERE SpaceId={space} AND BookId={book}").ToListAsync(Ct);
        Assert.Equal(2, lines.Count);
        Assert.Contains("امل", lines);
        Assert.Contains("CHAPTER", lines);
        Assert.Equal(snapshot, await db.Database.SqlQuery<string>($"SELECT Snapshot AS Value FROM books.Revisions WHERE SpaceId={space} AND BookId={book}").SingleAsync(Ct));
        Assert.Equal("LEGACY", await db.Database.SqlQuery<string>($"SELECT TitleKey AS Value FROM memories.Memories WHERE SpaceId={space} AND Id={memory}").SingleAsync(Ct));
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
