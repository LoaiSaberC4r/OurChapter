using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Publishing;
using OurChapter.Infrastructure.Persistence;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task WorkerProcessDeathAfterStagingLeavesOneRecoverableExport()
    {
        using var client = FreshClient();
        var (_, _, memory) = await WithMemory(client);
        var export = await Create(client, "exports", new OutputRequest(Guid.NewGuid(), "memory", memory.Id));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        await Prioritize(db, export.Id);
        // Testcontainer-only trigger stops SQL completion after the private stage was journaled.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER media.PausePublication ON media.Artifacts AFTER UPDATE AS
            IF EXISTS(SELECT 1 FROM inserted WHERE Published=1) WAITFOR DELAY '00:00:45'
            """, Ct);
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "OurChapter.Worker.dll"));
        start.Environment["ConnectionStrings__Database"] = db.Database.GetConnectionString();
        start.Environment["DOTNET_ENVIRONMENT"] = "Development";
        start.Environment["Storage__Root"] = app.Root;
        start.Environment["EmailOutbox__Enabled"] = "false";
        start.Environment["Backup__EveryHours"] = "0";
        using var process = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            while (!await db.Artifacts.AsNoTracking().AnyAsync(a => a.Target == export.Id && !a.Published, timeout.Token))
            {
                Assert.False(process.HasExited);
                await Task.Delay(200, timeout.Token);
            }
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync(Ct);
            db.Database.SetCommandTimeout(90);
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER media.PausePublication", Ct);
        }
        var intent = await db.Artifacts.AsNoTracking().SingleAsync(a => a.Target == export.Id, Ct);
        Assert.False(intent.Published);
        Assert.True(File.Exists(Path.Combine(app.Root, $"{intent.Temporary:N}.tmp")));
        Assert.False((await client.GetAsync(Api + "exports/" + export.Id + "/download", Ct)).IsSuccessStatusCode);
        await Prioritize(db, export.Id);
        await ProcessJobs();
        Assert.Equal(1, await db.Artifacts.CountAsync(a => a.Target == export.Id && a.Published, Ct));
        Assert.Equal(1, await db.Notices.CountAsync(n => n.Source == export.Id, Ct));
        Assert.NotEmpty(await client.GetByteArrayAsync(Api + "exports/" + export.Id + "/download", Ct));
    }
}
