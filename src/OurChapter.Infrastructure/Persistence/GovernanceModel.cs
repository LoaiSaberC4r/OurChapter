namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    public DbSet<Deletion> Deletions => Set<Deletion>();
    public DbSet<Approval> Approvals => Set<Approval>();
    public DbSet<PrivacyCase> Cases => Set<PrivacyCase>();
    private void ConfigureGovernance(ModelBuilder b)
    {
        b.Entity<SupportTicket>().ToTable("Support", "administration").HasIndex(x => new { x.UserId, x.Closed });
        b.Entity<Deletion>().ToTable("Deletions", "governance").HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Deletion>().HasIndex(x => new { x.SpaceId, x.Target }).IsUnique().HasFilter("[Closed] = 0");
        b.Entity<Approval>().ToTable("Approvals", "governance").HasKey(x => new { x.RequestId, x.UserId });
        b.Entity<Approval>().HasOne<Deletion>().WithMany().HasForeignKey(x => x.RequestId);
        b.Entity<PrivacyCase>().ToTable("PrivacyCases", "governance").HasIndex(x => new { x.UserId, x.At });
    }
}
