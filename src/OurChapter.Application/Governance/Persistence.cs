namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Deletion> Deletions { get; }
    DbSet<Approval> Approvals { get; }
    DbSet<PrivacyCase> Cases { get; }
}
