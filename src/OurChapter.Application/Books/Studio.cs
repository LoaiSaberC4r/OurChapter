using OurChapter.Application.Library;
namespace OurChapter.Application.Books;

public sealed record ShelfQuery(string? Search = null, bool? Draft = null, int Offset = 0, string Sort = "recent");
public sealed record NewBook(Guid Operation, Design Design);
public sealed record QuickBook(Guid Operation, string Title, Guid[] Memories);
public sealed record BookEdit(Guid Operation, int Version, Design Design, Guid? LayoutPreview = null);
public sealed record PageEdit(Guid Operation, int Version, Canvas Page, int Position);
public sealed record Transition(Guid Operation, int Version, Guid? LayoutPreview = null);
public sealed record BookInfo(Guid Id, string Title, bool Final, int Version, DateTimeOffset? Created, DateTimeOffset? Updated, Guid? CoverMediaId, int PageCount = 0, int ChapterCount = 0, int Editions = 0);
public sealed record RevisionInfo(int Number, Guid Author, string Action, DateTimeOffset? Recorded = null);
internal sealed record SourceExpectation(Guid Id, int Version);
public sealed record BookView(Guid Id, int Version, bool Final, Design Design);
public interface IRealtime { Task Publish(Changed change, CancellationToken ct); }

public sealed class Studio(IStore db, Actor actor, IRealtime realtime, TimeProvider clock, IAtomic atomic) : ISlice
{
    public IQueryable<Book> Visible() => db.Books.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    private async Task<Book> Load(Guid id, CancellationToken ct) => Found(await Visible().SingleOrDefaultAsync(x => x.Id == id, ct));
    public Task<List<BookInfo>> List(bool? draft, int offset, CancellationToken ct) => db.ListBooks(actor.Space, actor.User, draft, offset, ct);
    public Task<List<BookInfo>> Search(ShelfQuery query, CancellationToken ct)
    {
        Require((query.Search?.Length ?? 0) <= 200 && query.Offset >= 0 && query.Sort is "recent" or "title" or "oldest");
        return db.ListBooks(actor.Space, actor.User, query.Draft, query.Offset, ct, query.Search?.Trim(), query.Sort);
    }
    public async Task<BookView> Get(Guid id, CancellationToken ct)
    {
        var b = await Load(id, ct);
        return new(b.Id, b.Version, b.Final, await AvailableDesign(db, actor.Space, Design.Parse(b.Snapshot), ct));
    }
    public async Task<Design> Revision(Guid id, int number, CancellationToken ct)
    {
        var json = await db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id && x.Number == number && Visible().Any(b => b.Id == id))
            .Select(x => x.Snapshot).SingleOrDefaultAsync(ct);
        var design = await RevisionHistory.Read(db, actor.Space, id, number, Found(json), ct);
        return await AvailableDesign(db, actor.Space, design, ct);
    }
    public static async Task<Design> AvailableDesign(IStore db, Guid space, Design design, CancellationToken ct)
        => (await AvailableDesigns(db, space, [design], ct))[0];

    public static async Task<Design[]> AvailableDesigns(IStore db, Guid space, Design[] designs, CancellationToken ct)
    {
        var ready = new HashSet<Guid>();
        var any = false;
        foreach (var ids in designs.SelectMany(d => d.MediaIds()).Distinct().Chunk(512))
        {
            any = true;
            ready.UnionWith(await db.Assets.AsNoTracking().Where(a => a.SpaceId == space && a.Scope == "shared" &&
                a.State == "ready" && a.Deleted == null && ids.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct));
        }
        if (!any) return designs;
        Element FilterAttachments(Element item)
        {
            if (item.Attachments == null) return item;
            var visible = item.Attachments.Where(a => ready.Contains(a.Id)).ToArray();
            return visible.Length == 0 && string.IsNullOrWhiteSpace(item.Text)
                ? item with { Kind = "placeholder", Attachments = null, PrintFallback = null, Link = null }
                : item with { Attachments = visible };
        }
        Guid? Keep(Guid? id) => id.HasValue && ready.Contains(id.Value) ? id : null;
        return designs.Select(design => design with
        {
            Soundtrack = Keep(design.Soundtrack),
            Cover = Keep(design.Cover),
            Pages = design.Pages.Select(page => page with
            {
                Audio = Keep(page.Audio),
                Elements = page.Elements.Select(e => e.Media.HasValue && !ready.Contains(e.Media.Value)
                    ? e with { Media = null, Panorama = false, Kind = "placeholder", SourceField = null, Text = null, Link = null, Icon = null, PrintFallback = null } : FilterAttachments(e)).ToArray()
            }).ToArray()
        }).ToArray();
    }
    public async Task<List<RevisionInfo>> History(Guid id, int after, CancellationToken ct)
    {
        Require(await Visible().AnyAsync(x => x.Id == id, ct), "missing", 404);
        return await db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id && x.Number > after).OrderBy(x => x.Number).Take(100)
            .Select(x => new RevisionInfo(x.Number, x.Author, x.Action, x.Recorded)).ToListAsync(ct);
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
        {
            var stored = codes.Except(db.Qr.Local.Where(c => c.SpaceId == actor.Space && db.Qr.Entry(c).State == EntityState.Added).Select(c => c.Id)).ToArray();
            Require(await Publishing.Publishing.EligibleCodes(db, actor.Space, stored).CountAsync(ct) == stored.Length, "qr.invalid");
        }
        var elements = design.Pages.SelectMany(p => p.Elements).Where(e => e.Media != null);
        foreach (var kind in new[] { "photo", "video", "audio" })
        {
            var values = elements.Where(e => e.Kind == kind).Select(e => e.Media!.Value);
            if (kind == "photo" && design.Cover is Guid cover) values = values.Append(cover);
            if (kind == "audio") values = values.Concat(design.Pages.Select(p => p.Audio).Append(design.Soundtrack).OfType<Guid>());
            values = values.Concat(design.Pages.SelectMany(p => p.Elements).SelectMany(e => e.Attachments ?? [])
                .Where(a => a.Kind == kind).Select(a => a.Id));
            await Assets.RequireReady(db, actor.Space, values, kind, ct);
        }
    }
    internal async Task<Receipt?> Duplicate(Guid? id, Guid operation, string action, string hash, CancellationToken ct)
    {
        Require(operation != Guid.Empty);
        var prior = await db.Revisions.Where(x => x.SpaceId == actor.Space && x.Operation == operation)
            .Select(x => new { x.Author, x.BookId, x.Number, x.Action, x.RequestHash }).SingleOrDefaultAsync(ct);
        if (prior == null) return null;
        // Older revisions cannot prove the original request (for example a Quick Book's inputs).
        Require(prior.Action == action && prior.Author == actor.User && (id == null || id == prior.BookId) &&
            prior.RequestHash == hash, "operation.conflict", 409);
        Require(await Visible().AnyAsync(b => b.Id == prior.BookId, ct), "missing", 404);
        return new(prior.BookId, prior.Number);
    }
    private async Task<Receipt> Commit(Book book, Revision row, CancellationToken ct, SourceExpectation? source = null, Guid? preview = null, CatalogItem? catalog = null,
        Design? previous = null, PageEdit? edit = null)
    {
        await atomic.Run(async () =>
        {
            if (catalog != null)
                Require(await db.Catalog.AnyAsync(x => x.Id == catalog.Id && x.Published && x.Version == catalog.Version, ct),
                    "conflict", 409);
            if (source != null)
                Require(await db.Memories.AnyAsync(x => x.SpaceId == actor.Space && x.Id == source.Id &&
                    x.Deleted == null && x.Version == source.Version, ct), "conflict", 409);
            if (row.Action is "draft" or "save" or "finalize")
            {
                var design = Design.Parse(book.Snapshot);
                await Validate(db, actor, design, ct);
                if (preview.HasValue)
                    await LayoutPreview.RequireReady(db, actor, row.BookId, preview.Value, design, clock.GetUtcNow(), ct);
            }
            book.Stamp(clock.GetUtcNow(), row.Action == "draft");
            var stored = previous != null && edit != null
                ? await RevisionHistory.Compact(db, row, previous, edit.Position, edit.Page, ct) : row;
            db.Revisions.Add(stored with { Recorded = clock.GetUtcNow() });
            await Journey.Activity.Partner(db, actor, "book", row.BookId, clock.GetUtcNow(), ct);
            return true;
        }, ct);
        await realtime.Publish(new(row.SpaceId, row.BookId, row.Number, row.Action), ct);
        return new(row.BookId, row.Number);
    }
    public Task<Receipt> Create(NewBook request, CancellationToken ct) =>
        Create(request.Operation, Operations.Fingerprint(request), () => Task.FromResult(Found(request.Design)), ct);

    public Task<Receipt> Quick(QuickBook request, CancellationToken ct) =>
        Create(request.Operation, Operations.Fingerprint(request), () => Import(request.Title, request.Memories, ct), ct);

    public Task<Receipt> Copy(Guid id, Guid operation, CancellationToken ct) =>
        Create(operation, Operations.Fingerprint(new { id, operation }), async () =>
        {
            var source = (await Get(id, ct)).Design;
            var ids = source.Pages.SelectMany(p => p.Elements).Select(e => e.Qr).OfType<Guid>().Distinct().ToArray();
            if (ids.Length == 0) return source;
            var codes = await Publishing.Publishing.EligibleCodes(db, actor.Space, ids).AsNoTracking().ToListAsync(ct);
            Require(codes.Count == ids.Length, "qr.invalid");
            var clones = codes.ToDictionary(c => c.Id, c => QrReference.Create(actor.Space, c.Target, c.Kind, c.Scale, c.Color, c.Destination));
            db.Qr.AddRange(clones.Values);
            return source with { Pages = source.Pages.Select(p => p with { Elements = p.Elements.Select(e =>
                e.Qr is Guid qr ? e with { Qr = clones[qr].Id } : e).ToArray() }).ToArray() };
        }, ct);

    private async Task<Receipt> Create(Guid operation, string hash, Func<Task<Design>> load, CancellationToken ct)
    {
        if (await Duplicate(null, operation, "draft", hash, ct) is { } prior) return prior;
        var book = Book.Draft(actor.Space, await load());
        db.Books.Add(book);
        return await Commit(book, book.Record(actor.User, operation, "draft") with { RequestHash = hash }, ct);
    }
    public Task<Receipt> Save(Guid id, BookEdit request, CancellationToken ct) => Save(id, request, null, Operations.Fingerprint(request), ct);
    internal async Task<Receipt> Save(Guid id, BookEdit request, SourceExpectation? source, string hash, CancellationToken ct, CatalogItem? catalog = null)
    {
        if (await Duplicate(id, request.Operation, "save", hash, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        _ = Found(request.Design);
        var current = Design.Parse(book.Snapshot);
        var resized = (current.Size != request.Design.Size || current.Landscape != request.Design.Landscape) &&
            request.Design.Pages is { Length: > 0 };
        var row = book.Save(request.Version, actor.User, request.Operation, request.Design) with { RequestHash = hash };
        return await Commit(book, row, ct, source, resized ? request.LayoutPreview ?? Guid.Empty : null, catalog);
    }
    public Task<Receipt> Page(Guid id, PageEdit request, CancellationToken ct) => Page(id, request, null, Operations.Fingerprint(request), ct);
    internal async Task<Receipt> Page(Guid id, PageEdit request, SourceExpectation? source, string hash, CancellationToken ct)
    {
        Require(request.Page != null);
        if (await Duplicate(id, request.Operation, "save", hash, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        var current = Design.Parse(book.Snapshot);
        var safe = await AvailableDesign(db, actor.Space, current, ct);
        var pages = safe.Pages.Where(x => x.Id != request.Page!.Id).ToList();
        Require(request.Position >= 0 && request.Position <= pages.Count);
        pages.Insert(request.Position, request.Page!);
        var next = safe with { Pages = pages.ToArray() };
        var row = book.Save(request.Version, actor.User, request.Operation, next) with { RequestHash = hash };
        return await Commit(book, row, ct, source, previous: current, edit: request);
    }
    public async Task<Receipt> Change(Guid id, string action, Transition request, CancellationToken ct)
    {
        var hash = Operations.Fingerprint(request);
        if (await Duplicate(id, request.Operation, action, hash, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        if (action is "reopen" or "finalize")
            return await Commit(book, book.ChangeState(request.Version, actor.User, request.Operation, action == "finalize") with { RequestHash = hash }, ct);
        var history = db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id);
        var head = await history.SingleAsync(x => x.Number == book.Cursor, ct);
        var number = action == "redo" ? book.Redo : head.Parent;
        Require(number != null, "history.conflict", 409);
        var target = Found(await history.SingleOrDefaultAsync(x => x.Number == number, ct));
        if (RevisionHistory.IsPatch(target.Snapshot))
        {
            var design = await RevisionHistory.Read(db, actor.Space, id, target.Number, target.Snapshot, ct);
            target = target with { Snapshot = design.Snapshot() };
        }
        return await Commit(book, book.Navigate(request.Version, actor.User, request.Operation, head, target, action == "redo") with { RequestHash = hash }, ct);
    }
}
