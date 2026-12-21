namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    public DbSet<Publication> Publications => Set<Publication>();
    public DbSet<QrReference> Qr => Set<QrReference>();
    private void ConfigurePublishing(ModelBuilder b)
    {
        b.Entity<Publication>().ToTable("Exports", "publishing").HasIndex(x => new { x.UserId, x.Operation }).IsUnique();
        b.Entity<Publication>().HasIndex(x => new { x.SpaceId, x.Until });
        b.Entity<QrReference>().ToTable("References", "publishing").HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<QrReference>().HasIndex(x => new { x.SpaceId, x.Target });
    }
}
