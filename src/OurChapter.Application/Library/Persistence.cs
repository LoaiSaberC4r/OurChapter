namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Space> Spaces { get; }
    DbSet<Member> Members { get; }
    DbSet<Invitation> Invitations { get; }
    DbSet<Asset> Assets { get; }
    DbSet<Chunk> Chunks { get; }
    DbSet<Category> Categories { get; }
    DbSet<Memory> Memories { get; }
    DbSet<CatalogItem> Catalog { get; }
    DbSet<CatalogAsset> CatalogAssets { get; }
}
