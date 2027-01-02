namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    public DbSet<Space> Spaces => Set<Space>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<Chunk> Chunks => Set<Chunk>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Memory> Memories => Set<Memory>();
    public DbSet<CatalogItem> Catalog => Set<CatalogItem>();
    public DbSet<CatalogAsset> CatalogAssets => Set<CatalogAsset>();
    private void ConfigureLibrary(ModelBuilder b)
    {
        b.Entity<Invitation>().ToTable("Invitations", "couple").HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        b.Entity<Invitation>().HasIndex(x => x.Digest).IsUnique();
        b.Entity<Invitation>().HasIndex(x => x.SpaceId).IsUnique().HasFilter("[State] = N'pending'");
        b.Entity<CatalogItem>().ToTable("Catalog", "administration");
        var catAsset = b.Entity<CatalogAsset>();
        catAsset.ToTable("CatalogAssets", "administration");
        catAsset.Property(x => x.Kind).HasMaxLength(20);
        catAsset.Property(x => x.Mime).HasMaxLength(64);
        catAsset.Property(x => x.FileName).HasMaxLength(160);
        catAsset.Property(x => x.Hash).HasMaxLength(64);
        catAsset.HasIndex(x => new { x.Kind, x.Created });
        var asset = b.Entity<Asset>();
        asset.ToTable("Assets", "media");
        asset.Property(x => x.Digest).HasMaxLength(64);
        asset.HasIndex(x => new { x.SpaceId, x.Digest, x.Voice }).HasFilter("[Scope] = N'shared' AND [Digest] IS NOT NULL AND [Deleted] IS NULL");
        asset.Property(x => x.Kind).HasMaxLength(20);
        asset.Property<string>("MediaKey").HasComputedColumnSql("dbo.SearchKey([Mime]+N' '+[Kind])", stored: true);
        asset.HasIndex(x => new { x.SpaceId, x.Id, x.Kind }).IsUnique().HasFilter(null);
        asset.HasOne<Account>().WithMany().HasForeignKey(x => x.UserId);
        asset.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        asset.HasIndex(x => new { x.SpaceId, x.State, x.Deleted });
        asset.HasIndex(x => new { x.SpaceId, x.Created, x.Id })
            .IsDescending(false, true, false)
            .HasFilter("[Scope] = N'shared' AND [State] = N'ready' AND [Deleted] IS NULL");
        asset.HasIndex(x => new { x.UserId, x.Scope });
        asset.HasQueryFilter("ActorVisibility", x => x.SpaceId != null && x.SpaceId == Tenant || x.SpaceId == null && x.UserId == CurrentUser);
        b.Entity<Chunk>().ToTable("Chunks", "media").HasKey(x => new { x.AssetId, x.Offset });
        b.Entity<Chunk>().HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId);
        b.Entity<Category>().ToTable("Categories", "memories").HasAlternateKey(x => new { x.SpaceId, x.Id });
        b.Entity<Category>().HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        b.Entity<Category>().HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        var memory = b.Entity<Memory>();
        memory.ToTable("Memories", "memories", t =>
        {
            t.HasCheckConstraint("CK_Memory_Required", "LEN(LTRIM([Title]))>0 AND [Date]>'00010101'");
            t.UseSqlOutputClause(false);
        });
        memory.HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        memory.HasAlternateKey(x => new { x.SpaceId, x.Id });
        memory.Property<string>("PhotoKind").HasMaxLength(20).HasComputedColumnSql("CONVERT(nvarchar(20),N'photo')", stored: true);
        b.Entity<MemoryPhoto>().Property<string>("PhotoKind").HasMaxLength(20).HasComputedColumnSql("CONVERT(nvarchar(20),N'photo')", stored: true);
        memory.Property(x => x.Title).HasMaxLength(200);
        if (Database.IsSqlServer())
        {
            // Updated by memories.ProjectSearch in the same transaction. SQL
            // Server can expand computed keys back into repeated scalar calls.
            memory.Property<string>("TitleKey").HasMaxLength(200).ValueGeneratedOnAddOrUpdate();
            memory.Property<string>("LocationKey").ValueGeneratedOnAddOrUpdate();
            memory.Property<string>("BodyKey").ValueGeneratedOnAddOrUpdate();
            memory.HasIndex("SpaceId", "TitleKey", "Id").HasFilter("[Deleted] IS NULL");
            b.Entity<Category>().Property<string>("NameKey").HasComputedColumnSql("dbo.SearchKey([Name]+N' '+ISNULL([Arabic],N''))", stored: true);
            b.Entity<Category>().Property<string>("EnglishKey").HasComputedColumnSql("dbo.SearchKey([Name])", stored: true);
            b.Entity<Category>().Property<string>("ArabicKey").HasComputedColumnSql("dbo.SearchKey(ISNULL([Arabic],N''))", stored: true);
        }
        memory.HasIndex(x => new { x.SpaceId, x.Deleted, x.Date, x.Id })
            .IncludeProperties(x => new { x.Title, x.Primary, x.Location, x.Version });
        memory.HasIndex(x => new { x.SpaceId, x.Creator, x.Date });
        b.Entity<MemoryCategory>().HasIndex(x => new { x.SpaceId, x.CategoryId, x.MemoryId });
        memory.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        memory.HasOne<Asset>().WithMany().HasForeignKey(x => x.Primary);
        b.Entity<MemoryPhoto>().ToTable("Photos", "memories").HasKey(x => new { x.MemoryId, x.AssetId });
        b.Entity<MemoryPhoto>().HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<MemoryPhoto>().HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId);
        memory.HasMany(x => x.Photos).WithOne().HasForeignKey(x => new { x.SpaceId, x.MemoryId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        b.Entity<MemoryCategory>().ToTable("MemoryCategories", "memories").HasKey(x => new { x.MemoryId, x.CategoryId });
        b.Entity<MemoryCategory>().HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<MemoryCategory>().HasOne<Category>().WithMany().HasForeignKey(x => new { x.SpaceId, x.CategoryId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        memory.HasMany(x => x.Categories).WithOne().HasForeignKey(x => new { x.SpaceId, x.MemoryId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
    }
}
