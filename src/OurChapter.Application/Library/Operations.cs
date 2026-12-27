using System.Security.Cryptography;
using System.Text.Json;
namespace OurChapter.Application.Library;

public sealed record WorkStatus(Guid Id, string State, int Progress, string? Failure, int Version, Guid? Result, int Succeeded, int Processed, int Total);
public sealed record ItemResult(Guid Source, string? Outcome, Guid? Result, int? Version);
public sealed class Operations(IStore db, Actor actor, TimeProvider clock) : ISlice
{
    internal static string Fingerprint<T>(T request) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
    public IQueryable<Operation> Mine => db.Operations.Where(o => o.SpaceId == actor.Space && o.UserId == actor.User);
    public async Task<Operation> Get(Guid id, string kind, CancellationToken ct) =>
        Found(await Mine.SingleOrDefaultAsync(o => o.Id == id && o.Kind == kind, ct));
    public async Task<(Operation Row, bool Replay)> Start<T>(Guid key, string kind, T request, CancellationToken ct,
        bool store = false, TimeSpan? lifetime = null)
    {
        Require(key != Guid.Empty);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request);
        var fingerprint = Convert.ToHexString(SHA256.HashData(bytes));
        var row = await Mine.SingleOrDefaultAsync(o => o.Key == key, ct);
        if (row != null)
        {
            Require(row.Kind == kind && row.Fingerprint == fingerprint, "operation.conflict", 409);
            return (row, true);
        }
        if (kind is "generation" or "bulk" or "import")
        {
            var settings = await db.Catalog.AsNoTracking().Where(x => x.Kind == "setting" && x.Published && x.Definition != null)
                .Select(x => x.Definition!).ToListAsync(ct);
            foreach (var json in settings)
            {
                try
                {
                    var flag = JsonSerializer.Deserialize<Books.FeatureSwitch>(json, JsonSerializerOptions.Web);
                    Require(flag?.Key != kind || flag.Enabled != false, "feature.disabled", 409);
                }
                catch (JsonException) { /* Older catalog labels have no executable meaning. */ }
            }
        }
        var now = clock.GetUtcNow();
        row = new Operation
        {
            SpaceId = actor.Space,
            UserId = actor.User,
            Key = key,
            Kind = kind,
            Parameters = store ? System.Text.Encoding.UTF8.GetString(bytes) : null,
            Created = now,
            Expires = now + lifetime,
            Fingerprint = fingerprint
        };
        db.Operations.Add(row);
        return (row, false);
    }
    public void Enqueue(Operation op) => db.Jobs.Add(new Job
    {
        UserId = actor.User,
        SessionId = actor.Session,
        SpaceId = actor.Space,
        OperationId = op.Key,
        Kind = op.Kind,
        Target = op.Id,
        Due = clock.GetUtcNow()
    });
    // Active jobs first, followed by recent outcomes. Expose no command payload.
    public Task<List<Guid>> RecentBulk(bool restore, int offset, CancellationToken ct)
    {
        Require(offset >= 0);
        var now = clock.GetUtcNow();
        var since = now.AddDays(-7);
        var eligible = from op in Mine
                       join job in db.Jobs on op.Id equals job.Target
                       where op.Kind == "bulk" && job.Kind == "bulk" && job.UserId == actor.User &&
                           job.SpaceId == actor.Space && job.Retired == null && (op.Expires == null || op.Expires > now) &&
                           (!job.Done && !job.Failed || (job.Completed ?? op.Created) >= since) &&
                           op.Parameters != null && op.Parameters.Contains("\"Action\":\"restore\"") == restore
                       orderby job.Done || job.Failed, op.Created descending, op.Id
                       select op.Id;
        return eligible.Skip(offset).Take(20).ToListAsync(ct);
    }

    public async Task<WorkStatus> Status(Guid id, string kind, CancellationToken ct)
    {
        var row = await Get(id, kind, ct);
        var job = Found(await db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Target == id && j.Kind == kind && j.SpaceId == actor.Space && j.UserId == actor.User, ct));
        var counts = await Items(id).GroupBy(i => i.Outcome).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var total = counts.Sum(g => g.Count);
        var done = counts.Where(g => g.Key != null).Sum(g => g.Count);
        return new(id, job.State, total == 0 ? job.Progress : done * 100 / total, job.Failure, row.Version, row.Result,
            counts.Where(g => g.Key == "succeeded").Sum(g => g.Count), done, total);
    }
    private IQueryable<OperationItem> Items(Guid id) => db.OperationItems.Where(i => i.OperationId == id && i.SpaceId == actor.Space);
    public async Task<List<ItemResult>> List(Guid id, string kind, int offset, CancellationToken ct)
    {
        await Get(id, kind, ct);
        return await Items(id).OrderBy(i => i.Id).Skip(Math.Max(0, offset)).Take(100)
            .Select(i => new ItemResult(i.Source, i.Outcome, i.Result, i.ResultVersion)).ToListAsync(ct);
    }
    public async Task<Receipt> Control(Guid id, string kind, bool retry, CancellationToken ct)
    {
        var row = await Get(id, kind, ct);
        var job = Found(await db.Jobs.SingleOrDefaultAsync(j => j.Target == id && j.Kind == kind && j.SpaceId == actor.Space && j.UserId == actor.User, ct));
        if (retry) job.Retry(clock.GetUtcNow());
        else job.Cancel(clock.GetUtcNow());
        return new(row.Id, row.Version);
    }
}
