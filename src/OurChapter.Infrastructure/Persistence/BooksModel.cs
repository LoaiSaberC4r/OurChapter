namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    public DbSet<Book> Books => Set<Book>();
    public DbSet<Revision> Revisions => Set<Revision>();
    private void ConfigureBooks(ModelBuilder b)
    {
        b.Entity<Book>().ToTable("Books", "books", t => t.UseSqlOutputClause(false)).HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Book>().Property<string>("TitleKey").HasComputedColumnSql("dbo.SearchKey([Title])", stored: true);
        b.Entity<Book>().HasAlternateKey(x => new { x.SpaceId, x.Id });
        b.Entity<Book>().HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        b.Entity<Revision>().ToTable("Revisions", "books").HasKey(x => new { x.BookId, x.Number });
        b.Entity<Revision>().HasIndex(x => new { x.SpaceId, x.Operation }).IsUnique();
        b.Entity<Revision>().HasOne<Book>().WithMany().HasForeignKey(x => new { x.SpaceId, x.BookId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        b.Entity<Revision>().HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Revision>().Property(x => x.RequestHash).HasMaxLength(64);
    }
}
