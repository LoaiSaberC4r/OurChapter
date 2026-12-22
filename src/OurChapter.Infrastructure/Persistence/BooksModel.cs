namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    public DbSet<Book> Books => Set<Book>();
    public DbSet<Revision> Revisions => Set<Revision>();
    private void ConfigureBooks(ModelBuilder b)
    {
        b.Entity<Book>().ToTable("Books", "books").HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Book>().HasAlternateKey(x => new { x.SpaceId, x.Id });
        b.Entity<Book>().HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        b.Entity<Revision>().ToTable("Revisions", "books").HasKey(x => new { x.BookId, x.Number });
        b.Entity<Revision>().HasIndex(x => new { x.SpaceId, x.Operation }).IsUnique();
        b.Entity<Revision>().HasOne<Book>().WithMany().HasForeignKey(x => new { x.SpaceId, x.BookId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        b.Entity<Revision>().HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
    }
}
