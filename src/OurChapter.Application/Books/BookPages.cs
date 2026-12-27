namespace OurChapter.Application.Books;

public sealed record Anchor(Guid Page, int Revision = 0);
public sealed record PageRef(Guid Id, int Width, int Height, string? Chapter, string? Side, Guid? Spread);
public sealed record Manifest(Guid Id, int Version, bool Final, string Title, PageRef[] Pages, Guid? Resume, Binding? Binding, Guid? Soundtrack);
public interface IBookPageReader
{
    Task<Canvas?> Find(Guid book, Guid page, int revision, CancellationToken ct);
    Task<Manifest?> Index(Guid book, int revision, CancellationToken ct);
}

public sealed class BookPages(IBookPageReader reader, IStore db, Actor actor) : ISlice
{
    private IQueryable<Bookmark> Marks(Guid book, int revision) => db.Bookmarks.Where(m => m.SpaceId == actor.Space &&
        m.UserId == actor.User && m.BookId == book && m.Revision == revision);

    public async Task<Manifest> Index(Guid id, int revision, CancellationToken ct)
    {
        Require(revision >= 0);
        var manifest = Found(await reader.Index(id, revision, ct));
        var page = await Marks(id, revision).Select(m => (Guid?)m.PageId).SingleOrDefaultAsync(ct);
        return manifest with { Resume = manifest.Pages.Any(p => p.Id == page) ? page : null };
    }

    public async Task<Anchor> Mark(Guid book, Anchor input, CancellationToken ct)
    {
        var index = await Index(book, input.Revision, ct);
        Require(index.Pages.Any(p => p.Id == input.Page), "missing", 404);
        var current = await Marks(book, input.Revision).SingleOrDefaultAsync(ct);
        if (current == null) db.Bookmarks.Add(new Bookmark { BookId = book, Revision = input.Revision,
            SpaceId = actor.Space, UserId = actor.User, PageId = input.Page });
        else current.PageId = input.Page;
        await db.SaveChangesAsync(ct);
        return input;
    }
    public async Task<Canvas> Get(Guid book, Guid page, int revision, CancellationToken ct)
    {
        Require(revision >= 0);
        var canvas = Found(await reader.Find(book, page, revision, ct));
        var visible = await Studio.AvailableDesign(db, actor.Space, new Design("", [canvas]), ct);
        return visible.Pages[0];
    }
}
