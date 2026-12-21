using OurChapter.Application.Journey;
namespace OurChapter.Infrastructure.Persistence;

internal sealed class JourneyReadModel(OurChapterDbContext db, Actor actor) : IJourneyReadModel
{
    public IQueryable<Space> Spaces => db.Spaces.AsNoTracking().Where(x => x.Id == actor.Space && !x.Restricted);
    public IQueryable<Memory> Memories => db.Memories.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    public IQueryable<Asset> Assets => db.Assets.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Scope == "shared");
    public IQueryable<Book> Books => db.Books.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null);
}
