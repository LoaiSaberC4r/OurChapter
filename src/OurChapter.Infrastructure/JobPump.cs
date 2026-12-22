using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
namespace OurChapter.Infrastructure;

public interface IJobHandler
{
    string Kind { get; }
    Task Run(Job job, CancellationToken ct);
}

public sealed class JobPump(OurChapterDbContext db, TimeProvider clock, IEnumerable<IJobHandler> handlers, ILogger<JobPump> log)
{
    private static readonly Meter Meter = new("OurChapter");
    private static readonly Counter<int> Attempts = Meter.CreateCounter<int>("jobs.processed");
    private static readonly ActivitySource Source = new("OurChapter");
    public async Task<bool> Once(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = db.Jobs.Where(x => !x.Done && !x.Failed && x.Due <= now);
        var next = await due.OrderBy(x => x.Due).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (next is null) return false;
        var lease = Guid.NewGuid();
        if (await due.Where(x => x.Id == next).ExecuteUpdateAsync(u => u.SetProperty(x => x.Lease, lease)
            .SetProperty(x => x.Attempts, x => x.Attempts + 1).SetProperty(x => x.Due, now.AddMinutes(10)), ct) != 1) return true;
        var job = await db.Jobs.SingleAsync(x => x.Id == next && x.Lease == lease, ct);
        using var activity = Source.StartActivity(job.Kind, ActivityKind.Consumer);
        activity?.SetTag("correlation", job.Correlation);
        StagedJob? staged = null;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromMinutes(8));
            var token = deadline.Token;
            var handler = handlers.Single(h => h.Kind == job.Kind);
            staged = handler as StagedJob;
            if (staged != null) await staged.Run(job, token);
            // Hold privacy and recipient reads through commit for database-only delivery jobs.
            var guarded = staged != null || job.Kind is "purge" or "deliver" or "capsule" or "capsule-author" or "comment";
            await using var tx = guarded
                ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token) : null;
            if (guarded)
            {
                var check = clock.GetUtcNow();
                Require(await db.Jobs.AnyAsync(x => x.Id == job.Id && x.Lease == lease && !x.Done && !x.Failed && x.Due > check, token),
                    "conflict", 409);
            }
            var promote = false;
            if (staged != null) promote = await staged.Complete(job, token);
            else await handler.Run(job, token);
            job.Done = true;
            job.Lease = null;
            await db.SaveChangesAsync(token);
            if (promote) staged!.Promote(job.Target);
            if (tx != null) await tx.CommitAsync(token);
            Attempts.Add(1, new KeyValuePair<string, object?>("outcome", "ok"));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            var retry = clock.GetUtcNow().AddSeconds(Math.Pow(2, Math.Min(job.Attempts, 10)));
            await db.Jobs.Where(x => x.Id == next && x.Lease == lease).ExecuteUpdateAsync(u => u
                .SetProperty(x => x.Lease, (Guid?)null).SetProperty(x => x.Due, retry)
                .SetProperty(x => x.Failed, job.Attempts >= 5), ct);
            Attempts.Add(1, new KeyValuePair<string, object?>("outcome", "error"));
            log.LogWarning("Job {Kind} {Id} failed with {Type}, correlation {Correlation}", job.Kind, job.Id, ex.GetType().Name, job.Correlation);
        }
        finally
        {
            try { staged?.Discard(); }
            catch (IOException) { log.LogWarning("Staging cleanup deferred for job {JobId}", job.Id); }
        }
        return true;
    }
}
