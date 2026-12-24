using OurChapter.Application.Library;
namespace OurChapter.Infrastructure;

internal abstract class BatchJob(IServiceScopeFactory scopes) : IJobHandler
{
    public abstract string Kind { get; }
    protected abstract Task<Receipt> Apply(IServiceProvider services, Operation row, OperationItem item, CancellationToken ct);

    private static async Task<Operation> Bind(IServiceProvider services, Job job, CancellationToken ct)
    {
        var db = services.GetRequiredService<OurChapterDbContext>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        Require(await db.Jobs.AnyAsync(j => j.Id == job.Id && j.Lease == job.Lease && !j.CancelRequested &&
            !j.Done && j.Due > now, ct), "job.stopped", 409);
        Require(job.SessionId.HasValue && await services.GetRequiredService<Access>().Bind(job.UserId, job.SessionId.Value, ct) &&
            services.GetRequiredService<Actor>().Space == job.SpaceId, "auth.denied", 403);
        return await services.GetRequiredService<Operations>().Get(job.Target, job.Kind, ct);
    }

    public virtual async Task Run(Job job, CancellationToken ct)
    {
        while (true)
        {
            await using var batch = scopes.CreateAsyncScope();
            var db = batch.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            var row = await Bind(batch.ServiceProvider, job, ct);
            var ids = await db.OperationItems.Where(x => x.OperationId == row.Id && x.SpaceId == row.SpaceId && x.Outcome == null)
                .OrderBy(x => x.Id).Take(32).Select(x => x.Id).ToListAsync(ct);
            if (ids.Count == 0) return;
            foreach (var id in ids)
            {
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var store = services.GetRequiredService<OurChapterDbContext>();
                await using var tx = await store.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
                var current = await Bind(services, job, ct);
                var item = await store.OperationItems.SingleAsync(x => x.Id == id && x.SpaceId == row.SpaceId && x.OperationId == row.Id, ct);
                if (item.Outcome != null) continue;
                await tx.CreateSavepointAsync("BeforeItem", ct);
                try
                {
                    var result = await Apply(services, current, item, ct);
                    item.Record("succeeded", result.Id, result.Version);
                }
                catch (Rule ex) when (ex.Status is 400 or 404 or 409)
                {
                    // Apply may have executed SQL as well as tracked changes. Keep the
                    // outcome but roll back both forms of mutation on a rejected item.
                    await tx.RollbackToSavepointAsync("BeforeItem", ct);
                    store.ChangeTracker.Clear();
                    store.Attach(item);
                    item.Record(ex.Status switch { 404 => "unavailable", 409 => "conflict", _ => "invalid" });
                }
                await store.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
        }
    }
}

internal sealed class BulkJob(IServiceScopeFactory scopes) : BatchJob(scopes)
{
    public override string Kind => "bulk";
    protected override Task<Receipt> Apply(IServiceProvider services, Operation row, OperationItem item, CancellationToken ct) =>
        services.GetRequiredService<Bulk>().Apply(row, item, ct);
}
