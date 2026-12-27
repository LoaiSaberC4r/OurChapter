namespace OurChapter.Application.Books;

public sealed record Anchor(Guid Page, int Revision = 0);
public sealed record PageRef(Guid Id, int Width, int Height, string? Chapter, string? Side);
public sealed record Manifest(Guid Id, int Version, bool Final, string Title, PageRef[] Pages, Guid? Resume, Binding? Binding, Guid? Soundtrack);
public interface IBookPageReader
{
    Task<Canvas?> Find(Guid book, Guid page, CancellationToken ct);
}

public sealed class BookPages(IBookPageReader reader, IStore db, Actor actor) : ISlice
{
    private IQueryable<Bookmark> Marks(Guid book, int revision) => db.Bookmarks.Where(m => m.SpaceId == actor.Space &&
        m.UserId == actor.User && m.BookId == book && m.Revision == revision);

    public async Task<Manifest> Index(Guid id, int revision, CancellationToken ct)
    {
        var books = db.Books.AsNoTracking().Where(b => b.SpaceId == actor.Space && b.Id == id && b.Deleted == null);
        var row = Found(await books.Select(b => new { b.Version, b.Final, Snapshot = revision == 0 ? b.Snapshot :
            db.Revisions.Where(r => r.BookId == id && r.SpaceId == actor.Space && r.Number == revision).Select(r => r.Snapshot).FirstOrDefault() })
            .SingleOrDefaultAsync(ct));
        var design = Design.Parse(Found(row.Snapshot));
        var page = await Marks(id, revision).Select(m => (Guid?)m.PageId).SingleOrDefaultAsync(ct);
        var soundtrack = await db.Assets.Where(a => a.Id == design.Soundtrack && a.SpaceId == actor.Space && a.Deleted == null &&
            a.Scope == "shared" && a.State == "ready").Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct);
        return new(id, revision == 0 ? row.Version : revision, row.Final, design.Title,
            design.Pages.Select(p => new PageRef(p.Id, p.Width, p.Height, p.Chapter, p.Details?.CoverSide)).ToArray(),
            design.Pages.Any(p => p.Id == page) ? page : null, design.Binding, soundtrack);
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
    public async Task<Canvas> Get(Guid book, Guid page, CancellationToken ct)
    {
        var canvas = Found(await reader.Find(book, page, ct));
        var visible = await Studio.AvailableDesign(db, actor.Space, new Design("", [canvas]), ct);
        return visible.Pages[0];
    }
}
