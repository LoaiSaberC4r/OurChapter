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
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromMinutes(8));
            // Keep the privacy and approval reads locked until a destructive purge commits.
            await using var purge = job.Kind == "purge"
                ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, deadline.Token) : null;
            await handlers.Single(h => h.Kind == job.Kind).Run(job, deadline.Token);
            job.Done = true;
            job.Lease = null;
            await db.SaveChangesAsync(ct);
            if (purge != null) await purge.CommitAsync(ct);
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
        return true;
    }
}
