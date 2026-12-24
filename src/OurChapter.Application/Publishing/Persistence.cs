namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Publication> Publications { get; }
    Task RevokeSpacePublications(Guid space, CancellationToken ct);
    DbSet<QrReference> Qr { get; }
}
