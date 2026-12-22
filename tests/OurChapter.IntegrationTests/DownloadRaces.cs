using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Governance;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using OurChapter.Infrastructure.Media;
using OurChapter.Infrastructure.Persistence;
using System.Data.Common;
using System.Net.Http.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private sealed class DownloadBarrier : DbCommandInterceptor
    {
        private int validations;
        internal readonly TaskCompletionSource FirstBlock = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            // Authentication, first read, then the second 256 KiB authorization window.
            if (command.CommandText.Contains("[identity].[Sessions]", StringComparison.Ordinal) &&
                Interlocked.Increment(ref validations) == 3)
            {
                FirstBlock.TrySetResult();
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            }
            return result;
        }
    }

    [Theory]
    [InlineData("privacy")]
    [InlineData("session")]
    [InlineData("archive")]
    public async Task ActiveDownloadStopsAtTheNextAuthorizationWindow(string reason)
    {
        using var owner = FreshClient();
        var (space, _, memory) = await WithMemory(owner);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<PrivateStorage>();
        var user = await db.Members.Where(x => x.SpaceId == space).Select(x => x.UserId).SingleAsync(Ct);
        var bytes = new byte[768 * 1024];
        var asset = Asset.Start(user, space, "shared", "text/plain", bytes.Length, DateTimeOffset.UtcNow);
        asset.Append(0, bytes.Length);
        asset.Process(0, 0);
        Array.Fill(bytes, (byte)'a');
        await File.WriteAllBytesAsync(files.FilePath(asset.Id, "original"), bytes, Ct);
        db.Assets.Add(asset);
        await db.SaveChangesAsync(Ct);
        var url = Api + "media/" + asset.Id + "?original=true";
        string? revoke = null;
        if (reason == "archive")
        {
            var export = await Create(owner, "exports", new OutputRequest(Guid.NewGuid(), "world"));
            await ProcessJobs();
            revoke = Api + "exports/" + export.Id;
            url = revoke + "/download";
        }
        var gate = new DownloadBarrier();
        await using var host = app.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddDbContext<OurChapterDbContext>(o => o.AddInterceptors(gate))));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, Ct);
        response.EnsureSuccessStatusCode();
        using var received = new MemoryStream();
        var reading = response.Content.CopyToAsync(received, Ct);
        try
        {
            await Task.WhenAny(gate.FirstBlock.Task, reading).WaitAsync(TimeSpan.FromSeconds(30), Ct);
            Assert.True(gate.FirstBlock.Task.IsCompletedSuccessfully);
            if (reason == "privacy") await Create(owner, "privacy", new PrivacyInput("memory", memory.Id));
            else if (reason == "archive") (await owner.DeleteAsync(revoke, Ct)).EnsureSuccessStatusCode();
            else (await owner.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
        }
        finally { gate.Resume.TrySetResult(); }
        try { await reading.WaitAsync(TimeSpan.FromSeconds(30), Ct); }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException && !Ct.IsCancellationRequested) { }
        Assert.InRange(received.Length, 1, 256 * 1024);
        Assert.False((await owner.GetAsync(url, Ct)).IsSuccessStatusCode);
    }
}
