namespace OurChapter.Application.Governance;

public static class AdminPermissions
{
    public const string ClaimType = "permission";
    public const string PermissionsManage = "permissions.manage";

    public static readonly string[] All =
    [
        "accounts.manage",
        "couples.read",
        "platform.read",
        "settings.manage",
        "audit.read",
        "support.manage",
        "catalog.manage",
        "jobs.retry",
        "jobs.manage",
        "storage.manage",
        "backup.manage",
        PermissionsManage,
        "security.read",
        "search.manage"
    ];
}

public sealed record SecurityCount(string Event, int Occurrences);
public sealed record JobView(Guid Id, string Kind, string State, int Attempts, int MaxAttempts, int Progress, string? Failure,
    DateTimeOffset? Created, DateTimeOffset? Started, DateTimeOffset? Completed, DateTimeOffset Due);
public sealed record PermissionSet(string[] Permissions, string Version);
public sealed record StorageUsage(DateOnly Day, long Originals, long Derivatives, long Artifacts, long Temporary, long Retained, long Referenced);
public sealed record StorageHealth(int Published, int Staged, int Missing, int Damaged, DateTimeOffset? LastVerified);
public interface IOperationsAdmin
{
    Task<List<JobView>> Jobs(Guid? id, string? kind, string? state, int offset, CancellationToken ct);
    Task Cancel(Guid id, CancellationToken ct);
    string[] Grants();
    Task<PermissionSet> Permissions(Guid id, CancellationToken ct);
    Task<PermissionSet> Assign(Guid id, PermissionSet changes, CancellationToken ct);
    Task<StorageHealth> Storage(CancellationToken ct);
    Task<Receipt> Rebuild(Guid space, Guid operation, CancellationToken ct);
    Task<SecurityCount[]> Security(CancellationToken ct);
    Task<Receipt> Reconcile(Guid operation, CancellationToken ct);
    Task<StorageUsage> Usage(CancellationToken ct);
    Task<List<StorageUsage>> History(CancellationToken ct);
    Task<Receipt> Regenerate(Guid id, int version, Guid operation, CancellationToken ct);
}
