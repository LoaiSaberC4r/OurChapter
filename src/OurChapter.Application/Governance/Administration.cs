namespace OurChapter.Application.Governance;

public sealed record CatalogInput(string Kind, string English, string Arabic, string? Definition = null, bool Published = true, int Version = 0);
public sealed record CatalogView(Guid Id, string Kind, string English, string Arabic, string? Definition, int Version, bool Published);
public sealed record AccountInfo(Guid Id, string? Email, bool Confirmed, bool Suspended);
public sealed record PlatformStats(int Accounts, int Spaces, int Memories, int Books, long Bytes, int FailedJobs);
public sealed record AuditView(Guid UserId, Guid? Target, string Action, DateTimeOffset At);
public interface IAdministration
{
    Task<List<AccountInfo>> Accounts(int offset, CancellationToken ct);
    Task<PlatformStats> Stats(CancellationToken ct);
    Task Suspend(Guid id, bool value, CancellationToken ct);
    Task<Receipt> Publish(Guid? id, CatalogInput data, CancellationToken ct);
    Task<List<CatalogView>> Catalog(bool admin, CancellationToken ct);
    Task<List<AuditView>> Audit(int offset, CancellationToken ct);
    Task Retry(Guid id, CancellationToken ct);
}
