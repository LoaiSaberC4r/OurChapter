namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Capsule> Capsules { get; }
    DbSet<Notice> Notices { get; }
    DbSet<Interaction> Interactions { get; }
}
