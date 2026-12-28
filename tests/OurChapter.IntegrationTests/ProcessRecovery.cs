using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Publishing;
using OurChapter.Infrastructure.Media;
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
        // Hold a shared key lock. The worker can read the export and commit the
        // journal, but cannot UPDATE the export or reach the rename. A trigger
        // on Artifacts is incompatible with EF's OUTPUT without INTO.
        var connection = new SqlConnectionStringBuilder(db.Database.GetConnectionString())
        {
            ApplicationName = $"Recovery-{export.Id:N}"
        };
        await using var gate = new SqlConnection(db.Database.GetConnectionString());
        await gate.OpenAsync(Ct);
        await using var tx = (SqlTransaction)await gate.BeginTransactionAsync(Ct);
        using var command = gate.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT Id FROM publishing.Exports WITH (HOLDLOCK, ROWLOCK) WHERE Id=@id";
        command.Parameters.AddWithValue("@id", export.Id);
        Assert.Equal(export.Id, await command.ExecuteScalarAsync(Ct));
        const string blocked = """
            SELECT COUNT(*) FROM sys.dm_exec_requests r
            JOIN sys.dm_exec_sessions s ON r.session_id=s.session_id
            WHERE r.blocking_session_id=@@SPID AND s.program_name=@worker AND r.wait_type LIKE 'LCK[_]M[_]%'
            """;
        command.Parameters.AddWithValue("@worker", connection.ApplicationName);
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "OurChapter.Worker.dll"));
        start.Environment["ConnectionStrings__Database"] = connection.ConnectionString;
        start.Environment["DOTNET_ENVIRONMENT"] = "Development";
        start.Environment["Worker__Mode"] = "Standalone";
        start.Environment["Keys__Path"] = app.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["Keys:Path"];
        start.Environment["Storage__Root"] = app.Root;
        start.Environment["EmailOutbox__Enabled"] = "false";
        start.Environment["Backup__EveryHours"] = "0";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            // Keep cold CLR/host startup separate from the SQL lock deadline.
            command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name=@worker";
            while ((int)(await command.ExecuteScalarAsync(timeout.Token))! == 0)
            {
                Assert.False(process.HasExited, "Worker exited before opening its SQL session");
                await Task.Delay(100, timeout.Token);
            }
            TestContext.Current.TestOutputHelper?.WriteLine("Worker SQL session connected");
            timeout.CancelAfter(TimeSpan.FromSeconds(40));
            command.CommandText = blocked;
            while ((int)(await command.ExecuteScalarAsync(timeout.Token))! == 0)
            {
                Assert.False(process.HasExited, "Worker exited before the publication update");
                await Task.Delay(50, timeout.Token);
            }
            Assert.False(File.Exists(Path.Combine(app.Root, $"{export.Id:N}.zip")));
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync(CancellationToken.None);
            await tx.RollbackAsync(CancellationToken.None);
            // Never forward worker output or connection strings to TRX.
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"Worker exit={process.ExitCode} stdout={(await stdout).Length} stderr={(await stderr).Length} root={Path.GetFileName(app.Root)}");
        }
        var intent = await db.Artifacts.AsNoTracking().SingleAsync(a => a.Target == export.Id, Ct);
        Assert.False(intent.Published);
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Target == export.Id, Ct);
        Assert.Equal(job.Lease, intent.Lease);
        Assert.True(job.Started <= intent.Created && intent.Created < job.Due);
        var temporary = Path.Combine(app.Root, $"{intent.Temporary:N}.tmp");
        Assert.True(File.Exists(temporary));
        Assert.Equal(intent.Bytes, new FileInfo(temporary).Length);
        Assert.Equal(intent.Digest, Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(temporary, Ct))));
        TestContext.Current.TestOutputHelper?.WriteLine($"Claim {job.Started:O}, staged {intent.Created:O}, due {job.Due:O}, bytes {intent.Bytes}");
        Assert.False((await client.GetAsync(Api + "exports/" + export.Id + "/download", Ct)).IsSuccessStatusCode);
        await Prioritize(db, export.Id);
        await ProcessJobs();
        Assert.Equal(1, await db.Artifacts.CountAsync(a => a.Target == export.Id && a.Published, Ct));
        Assert.Equal(1, await db.Notices.CountAsync(n => n.Source == export.Id, Ct));
        var bytes = await client.GetByteArrayAsync(Api + "exports/" + export.Id + "/download", Ct);
        Assert.NotEmpty(bytes);
        var published = await db.Artifacts.AsNoTracking().SingleAsync(a => a.Target == export.Id && a.Published, Ct);
        Assert.Equal(published.Digest, Convert.ToHexString(SHA256.HashData(bytes)));
        await scope.ServiceProvider.GetRequiredService<StorageMaintenance>().Sweep(Ct);
        Assert.False(File.Exists(temporary));
        Assert.Equal(bytes, await client.GetByteArrayAsync(Api + "exports/" + export.Id + "/download", Ct));
    }
}
