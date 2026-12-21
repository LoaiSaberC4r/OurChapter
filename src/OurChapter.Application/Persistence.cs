namespace OurChapter.Application;

public partial interface IStore
{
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
    public Guid? Lease { get; set; }
    public int Attempts { get; set; }
    public bool Done { get; set; }
    public bool Failed { get; set; }
    public byte[] Stamp { get; private set; } = [];
}
