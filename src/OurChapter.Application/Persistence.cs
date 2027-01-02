namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Operation> Operations { get; }
    DbSet<OperationItem> OperationItems { get; }
    DbSet<Tag> Tags { get; }
    DbSet<MemoryTag> MemoryTags { get; }
    Task FlushTagBatch(CancellationToken ct);
    Task<Dictionary<Guid, string>> MemberDisplayNames(Guid space, IEnumerable<Guid> userIds, CancellationToken ct);
    Task<Dictionary<Guid, Guid>> MemberAvatars(Guid space, IEnumerable<Guid> userIds, CancellationToken ct);
    Task<Asset?> SpaceMemberAvatar(Guid space, Guid assetId, CancellationToken ct);
    DbSet<Job> Jobs { get; }
    Task<int> SaveChangesAsync(CancellationToken ct);
}

public sealed class Job : Entity
{
    public required string Kind { get; init; }
    public required Guid Target { get; init; }
    public required Guid UserId { get; init; }
    public Guid? SpaceId { get; init; }
    public required DateTimeOffset Due { get; set; }
    public string Correlation { get; init; } = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
    public Guid? OperationId { get; init; }
    public Guid? SessionId { get; init; }
    public DateTimeOffset? Created { get; set; }
    public DateTimeOffset? Started { get; set; }
    public DateTimeOffset? Completed { get; set; }
    public DateTimeOffset? RestoreAt { get; init; }
    public DateTimeOffset? Retired { get; set; }
    public int Progress { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public string? Failure { get; set; }
    public bool CancelRequested { get; set; }
    public bool Cancelled { get; set; }
    public string State => Cancelled ? "cancelled" : Done ? "completed" : Failed ? "failed" :
        CancelRequested ? "cancel-requested" : Lease.HasValue ? "running" : Attempts == 0 ? "pending" : "retry-scheduled";
    public void Cancel(DateTimeOffset now)
    {
        Require(Kind is "generation" or "bulk" or "import" or "reverse" or "backup" or "restore-check" or "export" or "reconcile" or "search-rebuild" or "derivatives", "job.unsupported", 409);
        Require(!Done || Cancelled, "conflict", 409);
        CancelRequested = true;
        if (Lease == null) { Cancelled = Done = true; Failed = false; Completed = now; }
    }
    public void Retry(DateTimeOffset now)
    {
        Require(Failed && !Done && Lease == null && !CancelRequested, "conflict", 409);
        Failed = false; Attempts = 0; Due = now; Completed = null; Failure = null;
    }
    public Guid? Lease { get; set; }
    public int Attempts { get; set; }
    public bool Done { get; set; }
    public bool Failed { get; set; }
    public byte[] Stamp { get; private set; } = [];
}
