using OurChapter.Application.Library;
namespace OurChapter.Application.Books;

public sealed record NewBook(Guid Operation, Design Design);
public sealed record QuickBook(Guid Operation, string Title, Guid[] Memories);
public sealed record BookEdit(Guid Operation, int Version, Design Design, Guid? LayoutPreview = null);
public sealed record PageEdit(Guid Operation, int Version, Canvas Page, int Position);
public sealed record Transition(Guid Operation, int Version, Guid? LayoutPreview = null);
public sealed record BookInfo(Guid Id, string Title, bool Final, int Version, DateTimeOffset? Created, DateTimeOffset? Updated);
public sealed record RevisionInfo(int Number, Guid Author, string Action);
internal sealed record SourceExpectation(Guid Id, int Version);
public sealed record BookView(Guid Id, int Version, bool Final, Design Design);
public interface IRealtime { Task Publish(Changed change, CancellationToken ct); }

public sealed class Studio(IStore db, Actor actor, IRealtime realtime, TimeProvider clock, IAtomic atomic) : ISlice
{
    public IQueryable<Book> Visible() => db.Books.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    private async Task<Book> Load(Guid id, CancellationToken ct) => Found(await Visible().SingleOrDefaultAsync(x => x.Id == id, ct));
    public Task<List<BookInfo>> List(bool? draft, int offset, CancellationToken ct) => Visible().Where(x => draft == null || x.Final != draft)
        .OrderByDescending(x => x.Id).Skip(Math.Max(0, offset)).Take(50).Select(x => new BookInfo(x.Id, x.Title, x.Final, x.Version, x.Created, x.Updated)).ToListAsync(ct);
    public async Task<BookView> Get(Guid id, CancellationToken ct)
    {
        var b = await Load(id, ct);
        return new(b.Id, b.Version, b.Final, await AvailableDesign(db, actor.Space, Design.Parse(b.Snapshot), ct));
    }
    public async Task<Design> Revision(Guid id, int number, CancellationToken ct)
    {
        var json = await db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id && x.Number == number && Visible().Any(b => b.Id == id))
            .Select(x => x.Snapshot).SingleOrDefaultAsync(ct);
        return await AvailableDesign(db, actor.Space, Design.Parse(Found(json)), ct);
    }
    public static async Task<Design> AvailableDesign(IStore db, Guid space, Design design, CancellationToken ct)
    {
        var ids = design.MediaIds().ToArray();
        if (ids.Length == 0) return design;
        var ready = (await db.Assets.AsNoTracking().Where(a => a.SpaceId == space && a.Scope == "shared" &&
            a.State == "ready" && a.Deleted == null && ids.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct)).ToHashSet();
        Guid? Keep(Guid? id) => id.HasValue && ready.Contains(id.Value) ? id : null;
        return design with
        {
            Soundtrack = Keep(design.Soundtrack),
            Cover = Keep(design.Cover),
            Pages = design.Pages.Select(page => page with
            {
                Audio = Keep(page.Audio),
                Elements = page.Elements.Select(e => e.Media.HasValue && !ready.Contains(e.Media.Value)
                    ? e with { Media = null, Kind = "placeholder", SourceField = null, Text = null, Link = null } : e).ToArray()
            }).ToArray()
        };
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
            .Select(x => new { x.Id, x.Title, x.Primary, x.Date, x.Description }).ToDictionaryAsync(x => x.Id, ct);
        Require(rows.Count == ids.Length, "missing", 404);
        return new Design(title, ids.Select(id => new Canvas(Guid.NewGuid(), 800, 1000, [
            new(Guid.NewGuid(), "photo", 40, 40, 720, 640, 0, Media: rows[id].Primary, SourceField: "primary"),
            new(Guid.NewGuid(), "text", 40, 700, 720, 65, 1, Text: rows[id].Title, FontSize: 30, SourceField: "title"),
            new(Guid.NewGuid(), "date", 40, 770, 720, 40, 2, Text: rows[id].Date.ToString("O"), SourceField: "date"),
            new(Guid.NewGuid(), "text", 40, 820, 720, 140, 3, Text: rows[id].Description, SourceField: "description")
        ], SourceMemory: id)).ToArray(), rows[ids[0]].Primary);
    }
    internal static async Task Validate(IStore db, Actor actor, Design design, CancellationToken ct)
    {
        _ = design.Snapshot();
        var codes = design.Pages.SelectMany(p => p.Elements).Select(e => e.Qr).OfType<Guid>().Distinct().ToArray();
        if (codes.Length != 0)
            Require(await db.Qr.CountAsync(x => x.SpaceId == actor.Space && codes.Contains(x.Id) && !x.Revoked, ct) == codes.Length, "qr.invalid");
        var elements = design.Pages.SelectMany(p => p.Elements).Where(e => e.Media != null);
        foreach (var kind in new[] { "photo", "video", "audio" })
        {
            var values = elements.Where(e => e.Kind == kind).Select(e => e.Media!.Value);
            if (kind == "photo" && design.Cover is Guid cover) values = values.Append(cover);
            if (kind == "audio") values = values.Concat(design.Pages.Select(p => p.Audio).Append(design.Soundtrack).OfType<Guid>());
            await Assets.RequireReady(db, actor.Space, values, kind, ct);
        }
    }
    internal async Task<Receipt?> Duplicate(Guid? id, Guid operation, string action, CancellationToken ct)
    {
        var prior = await db.Revisions.Where(x => x.SpaceId == actor.Space && x.Operation == operation)
            .Select(x => new { x.Author, x.BookId, x.Number, x.Action }).SingleOrDefaultAsync(ct);
        if (prior == null) return null;
        Require(prior.Action == action && prior.Author == actor.User && (id == null || id == prior.BookId), "operation.conflict", 409);
        return new(prior.BookId, prior.Number);
    }
    private async Task<Receipt> Commit(Book book, Revision row, CancellationToken ct, SourceExpectation? source = null, Guid? preview = null)
    {
        await atomic.Run(async () =>
        {
            if (source != null)
                Require(await db.Memories.AnyAsync(x => x.SpaceId == actor.Space && x.Id == source.Id &&
                    x.Deleted == null && x.Version == source.Version, ct), "conflict", 409);
            if (row.Action is "draft" or "save")
            {
                var design = Design.Parse(row.Snapshot);
                await Validate(db, actor, design, ct);
                if (preview.HasValue)
                    await LayoutPreview.RequireReady(db, actor, row.BookId, preview.Value, design, clock.GetUtcNow(), ct);
            }
            book.Stamp(clock.GetUtcNow(), row.Action == "draft");
            db.Revisions.Add(row);
            await Journey.Activity.Partner(db, actor, "book", row.BookId, clock.GetUtcNow(), ct);
            return true;
        }, ct);
        await realtime.Publish(new(row.SpaceId, row.BookId, row.Number, row.Action), ct);
        return new(row.BookId, row.Number);
    }
    public async Task<Receipt> Create(NewBook request, CancellationToken ct)
    {
        if (await Duplicate(null, request.Operation, "draft", ct) is { } prior) return prior;
        _ = Found(request.Design);
        var book = Book.Draft(actor.Space, request.Design);
        db.Books.Add(book);
        return await Commit(book, book.Record(actor.User, request.Operation, "draft"), ct);
    }
    public Task<Receipt> Save(Guid id, BookEdit request, CancellationToken ct) => Save(id, request, null, ct);
    private async Task<Receipt> Save(Guid id, BookEdit request, SourceExpectation? source, CancellationToken ct)
    {
        if (await Duplicate(id, request.Operation, "save", ct) is { } prior) return prior;
        var book = await Load(id, ct);
        _ = Found(request.Design);
        var current = Design.Parse(book.Snapshot);
        var resized = (current.Size != request.Design.Size || current.Landscape != request.Design.Landscape) &&
            request.Design.Pages is { Length: > 0 };
        var row = book.Save(request.Version, actor.User, request.Operation, request.Design);
        return await Commit(book, row, ct, source, resized ? request.LayoutPreview ?? Guid.Empty : null);
    }
    public Task<Receipt> Page(Guid id, PageEdit request, CancellationToken ct) => Page(id, request, null, ct);
    internal async Task<Receipt> Page(Guid id, PageEdit request, SourceExpectation? source, CancellationToken ct)
    {
        var book = await Get(id, ct);
        var pages = book.Design.Pages.Where(x => x.Id != request.Page.Id).ToList();
        Require(request.Position >= 0 && request.Position <= pages.Count);
        pages.Insert(request.Position, request.Page);
        return await Save(id, new(request.Operation, request.Version, book.Design with { Pages = pages.ToArray() }), source, ct);
    }
    public async Task<Receipt> Change(Guid id, string action, Transition request, CancellationToken ct)
    {
        if (await Duplicate(id, request.Operation, action, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        if (action is "reopen" or "finalize")
            return await Commit(book, book.ChangeState(request.Version, actor.User, request.Operation, action == "finalize"), ct);
        var history = db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id);
        var head = await history.SingleAsync(x => x.Number == book.Cursor, ct);
        var number = action == "redo" ? book.Redo : head.Parent;
        Require(number != null, "history.conflict", 409);
        var target = Found(await history.SingleOrDefaultAsync(x => x.Number == number, ct));
        return await Commit(book, book.Navigate(request.Version, actor.User, request.Operation, head, target, action == "redo"), ct);
    }
}
