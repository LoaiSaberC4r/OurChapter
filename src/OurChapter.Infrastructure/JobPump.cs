using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Options;
namespace OurChapter.Infrastructure;

public interface IJobHandler
{
    string Kind { get; }
    Task Run(Job job, CancellationToken ct);
}

public sealed class JobPump(OurChapterDbContext db, TimeProvider clock, IEnumerable<IJobHandler> handlers,
    ILogger<JobPump> log, JobPolicies policies, IServiceScopeFactory scopes, HeavyWorkCoordinator heavy)
{
    private static readonly Meter Meter = new("OurChapter");
    private static readonly Counter<int> Attempts = Meter.CreateCounter<int>("jobs.processed");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("jobs.duration", "s");
    private static readonly Histogram<double> QueueDelay = Meter.CreateHistogram<double>("jobs.queue.delay", "s");
    private static readonly Counter<int> Retries = Meter.CreateCounter<int>("jobs.retries");
    private static readonly ActivitySource Source = new("OurChapter");

    private async Task Renew(Guid id, Guid lease, JobPolicy policy, CancellationTokenSource deadline, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(policy.RenewSeconds), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                await using var scope = scopes.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var now = clock.GetUtcNow();
                if (await store.Jobs.Where(j => j.Id == id && j.Lease == lease && j.Due > now &&
                    !j.Done && !j.Failed && !j.CancelRequested).ExecuteUpdateAsync(u =>
                        u.SetProperty(j => j.Due, now.AddSeconds(policy.LeaseSeconds)), stop) != 1)
                {
                    await deadline.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch { await deadline.CancelAsync(); throw; }
    }

    public async Task<bool> Once(CancellationToken ct, bool lightweightOnly = false)
    {
        var now = clock.GetUtcNow();
        var due = db.Jobs.Where(x => !x.Done && !x.Failed && x.Due <= now);
        if (lightweightOnly)
            due = due.Where(x => x.Kind == "push" || x.Kind == "deliver" || x.Kind == "capsule" ||
                x.Kind == "comment" || x.Kind == "capsule-author" || x.Kind == "notify");
        var candidates = await due.OrderBy(x => x.Due).ThenBy(x => x.Id).Take(32)
            .Select(x => new { x.Id, x.Kind }).ToListAsync(ct);
        if (candidates.Count == 0) return false;
        var lease = Guid.NewGuid();
        Guid next = default;
        string? claimedKind = null;
        foreach (var candidate in candidates.DistinctBy(x => x.Kind))
        {
            if (!heavy.TryAcquire(candidate.Kind)) continue;
            var p = policies[candidate.Kind];
            // Range locks serialize the per-kind concurrency check across worker processes.
            int claimed;
            try
            {
                claimed = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [system].[Jobs] SET [Lease]={lease}, [Attempts]=[Attempts]+1, [MaxAttempts]={p.Attempts},
                   [Started]={now}, [Due]={now.AddSeconds(p.LeaseSeconds)}, [Failure]=NULL
                WHERE [Id]={candidate.Id} AND [Done]=0 AND [Failed]=0 AND [Due]<={now}
                  AND (SELECT COUNT(*) FROM [system].[Jobs] WITH (UPDLOCK,HOLDLOCK)
                       WHERE [Kind]={candidate.Kind} AND [Lease] IS NOT NULL AND [Due]>{now} AND [Done]=0) < {p.Concurrency}
                """, ct);
            }
            catch
            {
                heavy.Release(candidate.Kind);
                throw;
            }
            if (claimed == 1) { next = candidate.Id; claimedKind = candidate.Kind; break; }
            heavy.Release(candidate.Kind);
        }
        if (next == default) return false;
        try
        {
        var job = await db.Jobs.AsNoTracking().SingleAsync(x => x.Id == next && x.Lease == lease, ct);
        var policy = policies[job.Kind];
        var started = clock.GetTimestamp();
        var kind = new KeyValuePair<string, object?>("kind", job.Kind);
        if (job.Attempts > 1) Retries.Add(1, kind);
        else if (job.Created.HasValue) QueueDelay.Record(Math.Max(0, (now - job.Created.Value).TotalSeconds), kind);
        using var activity = Source.StartActivity(job.Kind, ActivityKind.Consumer);
        activity?.SetTag("correlation", job.Correlation);
        StagedJob? staged = null;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(policy.DeadlineSeconds));
            var token = deadline.Token;
            Require(!job.CancelRequested && job.Attempts <= policy.Attempts, "job.stopped", 409);
            var handler = handlers.Single(h => h.Kind == job.Kind);
            staged = handler as StagedJob;
            var guarded = job.Kind is "erase-account" or "erase-space" or "purge" or "deliver" or "capsule" or "capsule-author" or "comment";
            List<Artifact> records = [];
            if (!guarded)
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
                var heartbeat = Renew(next, lease, policy, deadline, stop.Token);
                try
                {
                    await handler.Run(job, token);
                    if (staged != null) records = await staged.Prepare(db, job, clock.GetUtcNow(), token);
                }
                finally { await stop.CancelAsync(); await heartbeat; }
            }
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
            var check = clock.GetUtcNow();
            var current = Found(await db.Jobs.SingleOrDefaultAsync(x => x.Id == next && x.Lease == lease &&
                !x.CancelRequested && !x.Done && !x.Failed && x.Due > check, token));
            var promote = staged != null && await staged.Complete(job, token);
            if (guarded) await handler.Run(job, token);
            if (promote)
            {
                Require(!await db.Artifacts.AnyAsync(a => a.Target == job.Target && a.Published, token), "conflict", 409);
                foreach (var record in records) record.Published = true;
            }
            else db.Artifacts.RemoveRange(records);
            current.Done = true;
            current.Completed = clock.GetUtcNow();
            current.Progress = 100;
            current.Lease = null;
            await db.SaveChangesAsync(token);
            Require(current.Due > clock.GetUtcNow(), "job.stopped", 409);
            if (promote) staged!.Promote(job.Target);
            await tx.CommitAsync(token);
            Attempts.Add(1, kind, new KeyValuePair<string, object?>("outcome", "ok"));
        }
        catch (Media.WaitingForAssets) when (job.Created > clock.GetUtcNow().AddSeconds(-policy.DeadlineSeconds))
        {
            var nextCheck = clock.GetUtcNow().AddSeconds(2);
            await db.Jobs.Where(x => x.Id == next && x.Lease == lease).ExecuteUpdateAsync(u => u
                .SetProperty(x => x.Lease, (Guid?)null).SetProperty(x => x.Attempts, x => x.Attempts - 1)
                .SetProperty(x => x.Due, nextCheck), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            var at = clock.GetUtcNow();
            var retry = at.AddSeconds(policy.BackoffSeconds * Math.Pow(2, Math.Min(job.Attempts - 1, 9)));
            var terminal = job.Attempts >= policy.Attempts;
            var code = ex is Rule rule ? rule.Code : ex is OperationCanceledException ? "job.timeout" : "job.failed";
            await db.Jobs.Where(x => x.Id == next && x.Lease == lease).ExecuteUpdateAsync(u => u
                .SetProperty(x => x.Lease, (Guid?)null).SetProperty(x => x.Due, retry)
                .SetProperty(x => x.Failure, x => x.CancelRequested ? null : code)
                .SetProperty(x => x.Completed, x => x.CancelRequested || terminal ? at : null)
                .SetProperty(x => x.Done, x => x.CancelRequested).SetProperty(x => x.Cancelled, x => x.CancelRequested)
                .SetProperty(x => x.Failed, x => !x.CancelRequested && terminal), ct);
            Attempts.Add(1, kind, new KeyValuePair<string, object?>("outcome", terminal ? "failed" : "retry"));
            log.LogWarning("Job {Kind} {Id} failed with {Type}, correlation {Correlation}", job.Kind, job.Id, ex.GetType().Name, job.Correlation);
        }
        finally
        {
            Duration.Record(clock.GetElapsedTime(started).TotalSeconds, kind);
            try { staged?.Discard(); }
            catch (IOException) { log.LogWarning("Staging cleanup deferred for job {JobId}", job.Id); }
        }
        }
        finally
        {
            if (claimedKind != null) heavy.Release(claimedKind);
        }
        return true;
    }
}
