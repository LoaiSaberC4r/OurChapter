using OurChapter.Application.Library;
namespace OurChapter.Application.Books;

public sealed record NewBook(Guid Operation, Design Design);
public sealed record QuickBook(Guid Operation, string Title, Guid[] Memories);
public sealed record BookEdit(Guid Operation, int Version, Design Design);
public sealed record PageEdit(Guid Operation, int Version, Canvas Page, int Position);
public sealed record Transition(Guid Operation, int Version);
public sealed record BookInfo(Guid Id, string Title, bool Final, int Version);
public sealed record RevisionInfo(int Number, Guid Author, string Action);
public sealed record BookView(Guid Id, int Version, bool Final, Design Design);
public interface IRealtime { Task Publish(Changed change, CancellationToken ct); }

public sealed class Studio(IStore db, Actor actor, IRealtime realtime) : ISlice
{
    public IQueryable<Book> Visible() => db.Books.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    private async Task<Book> Load(Guid id, CancellationToken ct) => Found(await Visible().SingleOrDefaultAsync(x => x.Id == id, ct));
    public Task<List<BookInfo>> List(bool? draft, int offset, CancellationToken ct) => Visible().Where(x => draft == null || x.Final != draft)
        .OrderByDescending(x => x.Id).Skip(Math.Max(0, offset)).Take(50).Select(x => new BookInfo(x.Id, x.Title, x.Final, x.Version)).ToListAsync(ct);
    public async Task<BookView> Get(Guid id, CancellationToken ct)
    {
        var b = await Load(id, ct);
        return new(b.Id, b.Version, b.Final, Design.Parse(b.Snapshot));
    }
    public async Task<Design> Revision(Guid id, int number, CancellationToken ct)
    {
        var json = await db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id && x.Number == number && Visible().Any(b => b.Id == id))
            .Select(x => x.Snapshot).SingleOrDefaultAsync(ct);
        return Design.Parse(Found(json));
    }
    public async Task<List<RevisionInfo>> History(Guid id, int after, CancellationToken ct)
    {
        Require(await Visible().AnyAsync(x => x.Id == id, ct), "missing", 404);
        return await db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id && x.Number > after).OrderBy(x => x.Number).Take(100)
            .Select(x => new RevisionInfo(x.Number, x.Author, x.Action)).ToListAsync(ct);
    }
    public async Task<Design> Import(string title, Guid[] ids, CancellationToken ct)
    {
        Require(ids is { Length: > 0 and <= 500 } && ids.Distinct().Count() == ids.Length);
        var rows = await db.Memories.Where(x => x.SpaceId == actor.Space && x.Deleted == null && ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Title, x.Primary, x.Date }).ToDictionaryAsync(x => x.Id, ct);
        Require(rows.Count == ids.Length, "missing", 404);
        return new Design(title, ids.Select(id => new Canvas(Guid.NewGuid(), 800, 1000, [
            new(Guid.NewGuid(),"photo",40,40,720,790,0,Media:rows[id].Primary),
            new(Guid.NewGuid(),"text",40,850,720,100,1,Text:rows[id].Title,FontSize:30)])).ToArray(), rows[ids[0]].Primary);
    }
    private async Task Validate(Design design, CancellationToken ct)
    {
        _ = design.Snapshot();
        var elements = design.Pages.SelectMany(p => p.Elements).Where(e => e.Media != null);
        foreach (var kind in new[] { "photo", "video", "audio" })
        {
            var values = elements.Where(e => e.Kind == kind).Select(e => e.Media!.Value);
            if (kind == "photo" && design.Cover is Guid cover) values = values.Append(cover);
            if (kind == "audio") values = values.Concat(design.Pages.Select(p => p.Audio).Append(design.Soundtrack).OfType<Guid>());
            await Assets.RequireReady(db, actor.Space, values, kind, ct);
        }
    }
    private async Task<Receipt?> Duplicate(Guid? id, Guid operation, CancellationToken ct)
    {
        var prior = await db.Revisions.Where(x => x.SpaceId == actor.Space && x.Operation == operation)
            .Select(x => new { x.Author, x.BookId, x.Number }).SingleOrDefaultAsync(ct);
        if (prior == null) return null;
        Require(prior.Author == actor.User && (id == null || id == prior.BookId), "operation.conflict", 409);
        return new(prior.BookId, prior.Number);
    }
    private async Task<Receipt> Commit(Revision row, CancellationToken ct)
    {
        db.Revisions.Add(row);
        await db.SaveChangesAsync(ct);
        await realtime.Publish(new(row.SpaceId, row.BookId, row.Number, row.Action), ct);
        return new(row.BookId, row.Number);
    }
    public async Task<Receipt> Create(NewBook request, CancellationToken ct)
    {
        if (await Duplicate(null, request.Operation, ct) is { } prior) return prior;
        await Validate(Found(request.Design), ct);
        var book = Book.Draft(actor.Space, request.Design);
        db.Books.Add(book);
        return await Commit(book.Record(actor.User, request.Operation, "draft"), ct);
    }
    public async Task<Receipt> Save(Guid id, BookEdit request, CancellationToken ct)
    {
        if (await Duplicate(id, request.Operation, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        await Validate(Found(request.Design), ct);
        return await Commit(book.Save(request.Version, actor.User, request.Operation, request.Design), ct);
    }
    public async Task<Receipt> Page(Guid id, PageEdit request, CancellationToken ct)
    {
        var book = await Get(id, ct);
        var pages = book.Design.Pages.Where(x => x.Id != request.Page.Id).ToList();
        Require(request.Position >= 0 && request.Position <= pages.Count);
        pages.Insert(request.Position, request.Page);
        return await Save(id, new(request.Operation, request.Version, book.Design with { Pages = pages.ToArray() }), ct);
    }
    public async Task<Receipt> Change(Guid id, string action, Transition request, CancellationToken ct)
    {
        if (await Duplicate(id, request.Operation, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        if (action is "reopen" or "finalize")
            return await Commit(book.ChangeState(request.Version, actor.User, request.Operation, action == "finalize"), ct);
        var history = db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id);
        var head = await history.SingleAsync(x => x.Number == book.Cursor, ct);
        var number = action == "redo" ? book.Redo : head.Parent;
        var target = Found(await history.SingleOrDefaultAsync(x => x.Number == number, ct));
        return await Commit(book.Navigate(request.Version, actor.User, request.Operation, head, target, action == "redo"), ct);
    }
}
