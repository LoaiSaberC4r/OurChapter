namespace OurChapter.Application.Governance;

public sealed record CatalogInput(string Kind, string English, string Arabic, string? Definition = null, bool Published = true, int Version = 0, bool RightsConfirmed = false);
public sealed record CatalogView(Guid Id, string Kind, string English, string Arabic, string? Definition, int Version, bool Published);
public sealed record CatalogAssetView(Guid Id, string Kind, string Mime, long Size, string FileName);
public sealed record AccountInfo(Guid Id, string? Email, bool Confirmed, bool Suspended);
public sealed record PlatformStats(int Accounts, int Spaces, int Memories, int Books, long Bytes, int FailedJobs, int Jobs, int PendingJobs, int RunningJobs);
public interface ISharedActivity
{
    Task<List<AuditView>> List(int offset, CancellationToken ct, Guid? before = null, bool personal = false, string? type = null, Guid? target = null);
}
public sealed record AuditView(Guid UserId, Guid? Target, string Action, DateTimeOffset At,
    Guid? Id = null, string? Fields = null, int? Version = null, string? Description = null, string? Author = null, Guid? AuthorAvatarId = null);
public sealed record CoupleInfo(Guid Id, bool Active, bool Restricted, int Members, int Memories, long OriginalBytes);
public sealed record TicketView(Guid Id, Guid UserId, string Topic, bool Closed, int Version);
public sealed record ServiceHealth(bool Database, int FailedJobs, int MissingObjects);
public interface IAdministration
{
    Task<List<CoupleInfo>> Couples(int offset, CancellationToken ct);
    Task<List<TicketView>> Tickets(bool admin, int offset, CancellationToken ct);
    Task<Receipt> Support(string topic, CancellationToken ct);
    Task Close(Guid id, int version, CancellationToken ct);
    Task<ServiceHealth> Health(int offset, CancellationToken ct);
    Task<List<AccountInfo>> Accounts(int offset, CancellationToken ct);
    Task<PlatformStats> Stats(CancellationToken ct);
    Task Suspend(Guid id, bool value, CancellationToken ct);
    Task<Receipt> Publish(Guid? id, CatalogInput data, CancellationToken ct);
    Task<List<CatalogView>> Catalog(bool admin, CancellationToken ct, bool settings = false);
    Task<CatalogAssetView> UploadCatalogAsset(string kind, bool rightsConfirmed, string? fileName, long? contentLength, Stream body, CancellationToken ct);
    Task<Download> ReadCatalogAsset(Guid id, CancellationToken ct);
    Task<List<AuditView>> Audit(int offset, CancellationToken ct);
    Task Retry(Guid id, CancellationToken ct);
}
