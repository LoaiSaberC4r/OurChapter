namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Publication> Publications { get; }
    DbSet<QrReference> Qr { get; }
}
