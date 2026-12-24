using System.Data.Common;
using System.Diagnostics.Metrics;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Media;
using OurChapter.Infrastructure.Persistence;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private sealed class FailCommitAfterRename(string path) : DbTransactionInterceptor
    {
        public bool Observed { get; private set; }
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(path)) return ValueTask.FromResult(result);
            Observed = true;
            throw new IOException("Injected interruption before SQL commit");
        }
    }

    [Fact]
    public async Task RenameBeforeRollbackCannotPublishOrDeleteARecoveredArchive()
    {
        var measurements = new ConcurrentQueue<string>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "OurChapter" && instrument.Name.StartsWith("jobs.", StringComparison.Ordinal))
                listener.EnableMeasurementEvents(instrument);
        };
        void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) where T : struct
        {
            if (tags.Length == 0 || !Equals(tags[0].Value, "export")) return;
            foreach (var tag in tags)
                if (tag.Key is not ("kind" or "outcome")) measurements.Enqueue("unexpected");
            measurements.Enqueue(instrument.Name + (tags.Length > 1 ? "." + tags[1].Value : ""));
        }
        meter.SetMeasurementEventCallback<double>(Record);
        meter.SetMeasurementEventCallback<int>(Record);
        meter.Start();
        using var c = FreshClient();
        var (_, _, memory) = await WithMemory(c);
        var export = await Create(c, "exports", new OutputRequest(Guid.NewGuid(), "memory", memory.Id));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        await Prioritize(db, export.Id);
        var path = Path.Combine(app.Root, $"{export.Id:N}.zip");
        var fault = new FailCommitAfterRename(path);
        await using var host = app.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddDbContext<OurChapterDbContext>(o => o.AddInterceptors(fault))));
        using var worker = host.Services.CreateScope();
        Assert.True(await worker.ServiceProvider.GetRequiredService<JobPump>().Once(Ct));
        Assert.True(fault.Observed);
        Assert.True(File.Exists(path));
        var url = Api + $"exports/{export.Id}/download";
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(url, Ct)).StatusCode);
        Assert.False(await db.Notices.AnyAsync(n => n.Source == export.Id, Ct));
        Assert.False((await db.Artifacts.SingleAsync(a => a.Target == export.Id, Ct)).Published);
        await Prioritize(db, export.Id);
        await ProcessJobs();
        var bytes = await c.GetByteArrayAsync(url, Ct);
        await scope.ServiceProvider.GetRequiredService<StorageMaintenance>().Sweep(Ct);
        await ProcessJobs();
        Assert.True((await db.Artifacts.AsNoTracking().SingleAsync(a => a.Target == export.Id, Ct)).Published);
        Assert.Equal(1, await db.Notices.CountAsync(n => n.Source == export.Id, Ct));
        Assert.Equal(bytes, await c.GetByteArrayAsync(url, Ct));
        Assert.DoesNotContain("unexpected", measurements);
        foreach (var name in new[] { "jobs.processed.retry", "jobs.retries", "jobs.processed.ok", "jobs.duration", "jobs.queue.delay" })
            Assert.Contains(name, measurements);
    }

    private sealed class CommitBarrier : DbTransactionInterceptor
    {
        internal readonly TaskCompletionSource Staged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (eventData.IsolationLevel == System.Data.IsolationLevel.Serializable)
            {
                Staged.TrySetResult();
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken);
            }
            return result;
        }
    }

    private static async Task Prioritize(OurChapterDbContext db, Guid target)
    {
        Assert.Equal(1, await db.Jobs.Where(j => j.Target == target && !j.Done && !j.Failed)
            .ExecuteUpdateAsync(u => u.SetProperty(j => j.Due, DateTimeOffset.UnixEpoch), Ct));
    }

    private async Task DuringCommit(OurChapterDbContext db, Guid target, Func<Task> change, int staged = 1)
    {
        await Prioritize(db, target);
        var gate = new CommitBarrier();
        await using var worker = app.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddDbContext<OurChapterDbContext>(o => o.AddInterceptors(gate))));
        using var scope = worker.Services.CreateScope();
        var before = Directory.GetFiles(app.Root, "*.tmp");
        var task = scope.ServiceProvider.GetRequiredService<JobPump>().Once(Ct);
        try
        {
            await Task.WhenAny(gate.Staged.Task, task).WaitAsync(TimeSpan.FromSeconds(45), Ct);
            Assert.True(gate.Staged.Task.IsCompletedSuccessfully, "Job stopped before the commit boundary");
            var pending = Directory.GetFiles(app.Root, "*.tmp").Except(before).ToArray();
            Assert.Equal(staged, pending.Length);
            Assert.All(pending, path => Assert.True(new FileInfo(path).Length > 0));
            await change();
        }
        finally
        {
            gate.Resume.TrySetResult();
            Assert.True(await task);
        }
        Assert.Empty(Directory.GetFiles(app.Root, "*.tmp").Except(before));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UploadCommitChecksLiveScopeAndCancellation(bool restrict)
    {
        using var c = FreshClient();
        var (_, _, memory) = await WithMemory(c);
        var address = Api + "media/uploads";
        var batch = await c.PostAsJsonAsync(address, new[] { new Upload("shared", "text/plain", 4) }, Ct);
        var asset = Assert.Single((await batch.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!);
        var url = address + "/" + asset.Id;
        var gate = new CommitBarrier();
        await using var host = app.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddDbContext<OurChapterDbContext>(o => o.AddInterceptors(gate))));
        using var paused = host.CreateClient();
        paused.DefaultRequestHeaders.Authorization = c.DefaultRequestHeaders.Authorization;
        var before = Directory.GetFiles(app.Root, "*.part");
        using var body = new ByteArrayContent("test"u8.ToArray());
        var sending = paused.PutAsync(url + "?offset=0", body, Ct);
        try
        {
            await Task.WhenAny(gate.Staged.Task, sending).WaitAsync(TimeSpan.FromSeconds(30), Ct);
            Assert.True(gate.Staged.Task.IsCompletedSuccessfully);
            Assert.Single(Directory.GetFiles(app.Root, "*.part").Except(before));
            if (restrict) await Create(c, "privacy", new PrivacyInput("memory", memory.Id));
            else (await c.DeleteAsync(url, Ct)).EnsureSuccessStatusCode();
        }
        finally { gate.Resume.TrySetResult(); }
        Assert.Equal(restrict ? HttpStatusCode.Unauthorized : HttpStatusCode.Conflict, (await sending).StatusCode);
        Assert.Empty(Directory.GetFiles(app.Root, "*.part").Except(before));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        Assert.False(await db.Chunks.AnyAsync(x => x.AssetId == asset.Id, Ct));
        Assert.False(await db.Jobs.AnyAsync(x => x.Target == asset.Id, Ct));
    }

    [Theory]
    [InlineData("revoke")]
    [InlineData("logout")]
    [InlineData("privacy")]
    [InlineData("pdf")]
    [InlineData("lease")]
    public async Task PublicationChecksCurrentAuthorityAfterRendering(string action)
    {
        Assert.SkipWhen(action == "pdf" && Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        using var c = FreshClient();
        var (_, _, memory) = await WithMemory(c);
        var pdf = action == "pdf";
        Guid? book = pdf ? (await Create(c, "books/quick", new QuickBook(Guid.NewGuid(), "race", [memory.Id]))).Id : null;
        var receipt = await Create(c, "exports", new OutputRequest(Guid.NewGuid(), pdf ? "pdf" : "world", book));
        var endpoint = Api + "exports/" + receipt.Id;
        var path = Path.Combine(app.Root, receipt.Id.ToString("N") + (pdf ? ".pdf" : ".zip"));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var replacement = Guid.NewGuid();
        await DuringCommit(db, receipt.Id, async () =>
        {
            Assert.False(File.Exists(path));
            if (action == "lease")
                Assert.Equal(1, await db.Jobs.Where(x => x.Target == receipt.Id && x.Lease != null)
                    .ExecuteUpdateAsync(u => u.SetProperty(j => j.Lease, replacement), Ct));
            else if (action == "revoke") (await c.DeleteAsync(endpoint, Ct)).EnsureSuccessStatusCode();
            else if (action == "logout") (await c.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
            else await Create(c, "privacy", new PrivacyInput("memory", memory.Id));
        });
        Assert.False(File.Exists(path));
        Assert.False(await db.Notices.AnyAsync(n => n.Source == receipt.Id, Ct));
        Assert.False((await c.GetAsync(endpoint + "/download", Ct)).IsSuccessStatusCode);
        if (action != "lease")
        {
            Assert.True(await db.Publications.AnyAsync(x => x.Id == receipt.Id && x.State == "revoked", Ct));
            Assert.True(await db.Jobs.AnyAsync(x => x.Target == receipt.Id && x.Done, Ct));
            return;
        }
        Assert.True(await db.Jobs.AnyAsync(x => x.Target == receipt.Id && x.Lease == replacement && !x.Done, Ct));
        await Prioritize(db, receipt.Id);
        await ProcessJobs();
        await ProcessJobs();
        Assert.Equal(1, await db.Notices.CountAsync(n => n.Source == receipt.Id && n.Kind == "export", Ct));
        using var archive = new ZipArchive(new MemoryStream(await c.GetByteArrayAsync(endpoint + "/download", Ct)));
        Assert.NotNull(archive.GetEntry("memories/" + memory.Id + ".json"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurgeHonorsHoldOrRestorationBeforeTakingLocks(bool hold)
    {
        using var c = FreshClient();
        var (_, photo, memory) = await WithMemory(c);
        var request = await Create(c, "deleted", new RemovalInput("memory", memory.Id, memory.Version));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var restore = Api + "deleted/" + request.Id + "/restore?version=1";
        if (hold)
            await db.Deletions.IgnoreQueryFilters(["ActorVisibility"]).Where(d => d.Id == request.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.Due, DateTimeOffset.UnixEpoch), Ct);
        await DuringCommit(db, request.Id, async () =>
        {
            if (hold) await Create(c, "privacy", new PrivacyInput("media", photo));
            else (await c.PostAsync(restore, null, Ct)).EnsureSuccessStatusCode();
        }, 0);
        var saved = await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).SingleAsync(m => m.Id == memory.Id, Ct);
        Assert.Equal(hold, saved.Deleted.HasValue);
        Assert.Equal(!hold, (await c.GetAsync(Api + "memories/" + memory.Id, Ct)).IsSuccessStatusCode);
        Assert.False((await c.PostAsync(restore, null, Ct)).IsSuccessStatusCode);
        Assert.Equal(!hold, await db.Jobs.AnyAsync(j => j.Target == request.Id && j.Done, Ct));
    }

    private async Task<Guid> UploadBytes(HttpClient c, byte[] bytes, string mime = "image/png", bool voice = false, string scope = "shared")
    {
        var url = Api + "media/uploads";
        var started = await c.PostAsJsonAsync(url, new[] { new Upload(scope, mime, bytes.Length, voice) }, Ct);
        var id = (await started.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!.Single().Id;
        const int size = 4 * 1024 * 1024;
        for (var offset = 0; offset < bytes.Length; offset += size)
        {
            using var payload = new ByteArrayContent(bytes, offset, Math.Min(size, bytes.Length - offset));
            (await c.PutAsync(url + "/" + id + "?offset=" + offset, payload, Ct)).EnsureSuccessStatusCode();
        }
        return id;
    }

    [Theory]
    [InlineData("privacy")]
    [InlineData("storage")]
    [InlineData("duplicates")]
    public async Task ProcessingRechecksAccessAndRetainsRetryInput(string action)
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_SCANNER") == null, "Requires scanner and FFmpeg");
        using var c = FreshClient();
        var (_, _, memory) = await WithMemory(c);
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAACXBIWXMAAAABAAAAAQBPJcTWAAAAIUlEQVR4nGP8y0AaYCFRPcOoBmIAC1GqkMCoBmIAyaEEAGgAATusqEGCAAAAAElFTkSuQmCC");
        var id = await UploadBytes(c, bytes);
        var url = Api + "media/uploads/" + id;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<PrivateStorage>();
        var key = await db.Chunks.Where(x => x.AssetId == id).Select(x => x.Key).SingleAsync(Ct);
        if (action == "storage")
        {
            files.Remove(key, "part");
            await db.Jobs.Where(x => x.Target == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Attempts, 4), Ct);
            await Prioritize(db, id);
            await ProcessJobs();
            Assert.Equal("failed", (await c.GetFromJsonAsync<UploadState>(url, Ct))!.State);
            Assert.False(File.Exists(files.FilePath(id, "original")));
            await File.WriteAllBytesAsync(files.FilePath(key, "part"), bytes, Ct);
            (await c.PostAsync(url + "/retry", null, Ct)).EnsureSuccessStatusCode();
            await ProcessJobs();
            Assert.Equal(bytes, await c.GetByteArrayAsync(Api + "media/" + id + "?original=true", Ct));
            Assert.NotEmpty(await c.GetByteArrayAsync(Api + "media/" + id + "?preview=true", Ct));
            Assert.Equal(1, await db.Jobs.CountAsync(x => x.Target == id && x.Kind == "parts", Ct));
            Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync(url + "/retry", null, Ct)).StatusCode);
            return;
        }
        Guid? duplicate = null;
        await DuringCommit(db, id, async () =>
        {
            Assert.False(File.Exists(files.FilePath(id, "thumb")));
            if (action == "privacy") await Create(c, "privacy", new PrivacyInput("memory", memory.Id));
            else
            {
                duplicate = await UploadBytes(c, bytes);
                await Prioritize(db, duplicate.Value);
                using var second = app.Services.CreateScope();
                Assert.True(await second.ServiceProvider.GetRequiredService<JobPump>().Once(Ct));
            }
        }, 2);
        Assert.False(File.Exists(files.FilePath(id, "thumb")));
        Assert.False(File.Exists(files.FilePath(id, "original")));
        Assert.False((await c.GetAsync(Api + "media/" + id, Ct)).IsSuccessStatusCode);
        if (duplicate.HasValue)
        {
            var state = await c.GetFromJsonAsync<UploadState>(url, Ct);
            Assert.Equal("duplicate", state!.State);
            Assert.Equal(duplicate, state.DuplicateOf);
            Assert.Equal(bytes, await c.GetByteArrayAsync(Api + "media/" + duplicate + "?original=true", Ct));
        }
        else
        {
            Assert.True(File.Exists(files.FilePath(key, "part")));
            Assert.False(await db.Jobs.AnyAsync(j => j.Target == id && j.Done, Ct));
            Assert.False((await c.GetAsync(url, Ct)).IsSuccessStatusCode);
        }
    }
}
