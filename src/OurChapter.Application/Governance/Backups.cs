namespace OurChapter.Application.Governance;

public sealed record BackupStatus(Guid Id, string State, DateTimeOffset? Created, DateTimeOffset? Completed, string? Failure,
    string? Verification, DateTimeOffset? Verified, DateTimeOffset? RestoreAt, DateTimeOffset? Retired, string? VerificationFailure);
public interface IBackups
{
    Task<Receipt> Start(Guid operation, CancellationToken ct);
    Task<Receipt> Verify(Guid id, DateTimeOffset? until, CancellationToken ct);
    Task<List<BackupStatus>> List(Guid? id, int offset, CancellationToken ct);
}
