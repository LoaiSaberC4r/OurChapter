using System.Text.Json;
using OurChapter.Application.Library;
namespace OurChapter.Application.Books;

public sealed record ShelfQuery(string? Search = null, bool? Draft = null, int Offset = 0, string Sort = "recent");
public sealed record NewBook(Guid Operation, Design Design);
public sealed record QuickBook(Guid Operation, string Title, Guid[] Memories);
public sealed record BookEdit(Guid Operation, int Version, Design Design, Guid? LayoutPreview = null);
public sealed record PageEdit(Guid Operation, int Version, Canvas Page, int Position);
public sealed record Transition(Guid Operation, int Version, Guid? LayoutPreview = null);
public sealed record BookInfo(Guid Id, string Title, bool Final, int Version, DateTimeOffset? Created, DateTimeOffset? Updated, Guid? CoverMediaId, int PageCount = 0, int ChapterCount = 0, int Editions = 0);
public sealed record RevisionInfo(int Number, Guid Author, string Action, DateTimeOffset? Recorded = null, string? AuthorName = null, int? Edition = null);
internal sealed record SourceExpectation(Guid Id, int Version);
public sealed record BookView(Guid Id, int Version, bool Final, Design Design, int Editions = 0, bool CanUndo = false, bool CanRedo = false);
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

    public static async Task<Design> LoadDesign(IStore db, Guid space, Book book, CancellationToken ct)
    {
        var header = Design.Parse(book.Snapshot);
        if (book.StorageVersion != 1) return header;
        var raw = await db.BookPages.AsNoTracking()
            .Where(p => p.SpaceId == space && p.BookId == book.Id)
            .OrderBy(p => p.Position)
            .Select(p => p.CanvasJson)
            .ToListAsync(ct);
        var pages = new Canvas[raw.Count];
        for (var i = 0; i < raw.Count; i++) pages[i] = JsonSerializer.Deserialize<Canvas>(raw[i])!;
        return header with { Pages = pages };
    }

    internal static (string HeaderJson, string[] PageJson, int PayloadBytes) PartitionDesign(Design design)
    {
        var headerJson = JsonSerializer.Serialize(design with { Pages = [] });
        var pageJson = new string[design.Pages.Length];
        var bytes = headerJson.Length + (design.Pages.Length > 1 ? design.Pages.Length - 1 : 0);
        for (var i = 0; i < design.Pages.Length; i++)
        {
            pageJson[i] = JsonSerializer.Serialize(design.Pages[i]);
            bytes += pageJson[i].Length;
        }
        return (headerJson, pageJson, bytes);
    }

    internal static async Task SyncAllPages(IStore db, Book book, Design design, string[] pageJson, bool existing, CancellationToken ct)
    {
        if (existing)
        {
            await db.BookElementKeys.Where(k => k.SpaceId == book.SpaceId && k.BookId == book.Id).ExecuteDeleteAsync(ct);
            await db.BookPages.Where(p => p.SpaceId == book.SpaceId && p.BookId == book.Id).ExecuteDeleteAsync(ct);
        }
        var pages = new BookPage[design.Pages.Length];
        var keys = new List<BookElementKey>();
        var trackKeys = design.Binding != null;
        for (var i = 0; i < design.Pages.Length; i++)
        {
            var page = design.Pages[i];
            pages[i] = new BookPage
            {
                SpaceId = book.SpaceId,
                BookId = book.Id,
                PageId = page.Id,
                Position = i,
                Width = page.Width,
                Height = page.Height,
                Chapter = page.Chapter,
                ChapterId = page.Details?.ChapterId,
                CoverSide = page.Details?.CoverSide,
                Spread = page.Details?.Spread,
                SourceMemory = page.SourceMemory,
                CanvasJson = pageJson[i]
            };
            if (!trackKeys) continue;
            foreach (var element in page.Elements)
                keys.Add(new BookElementKey { SpaceId = book.SpaceId, BookId = book.Id, PageId = page.Id, KeyId = element.Id, IsGroup = false });
            foreach (var group in page.Elements.Select(e => e.Style?.Group).OfType<Guid>().Distinct())
                keys.Add(new BookElementKey { SpaceId = book.SpaceId, BookId = book.Id, PageId = page.Id, KeyId = group, IsGroup = true });
        }
        if (pages.Length > 0) db.BookPages.AddRange(pages);
        if (keys.Count > 0) db.BookElementKeys.AddRange(keys);
    }

    public async Task<BookView> Get(Guid id, CancellationToken ct)
    {
        var b = await Load(id, ct);
        var design = await AvailableDesign(db, actor.Space, await LoadDesign(db, actor.Space, b, ct), ct);
        var editions = await db.Revisions.AsNoTracking()
            .CountAsync(r => r.SpaceId == actor.Space && r.BookId == id && r.Action == "finalize", ct);
        bool canUndo = false, canRedo = false;
        if (!b.Final)
        {
            var markers = await db.Revisions.AsNoTracking()
                .Where(r => r.SpaceId == actor.Space && r.BookId == id &&
                    (r.Number == b.Cursor || b.Redo != null && r.Number == b.Redo))
                .Select(r => new { r.Number, r.Author, r.Parent })
                .ToListAsync(ct);
            var head = markers.FirstOrDefault(r => r.Number == b.Cursor);
            var redoTarget = b.Redo.HasValue ? markers.FirstOrDefault(r => r.Number == b.Redo.Value) : null;
            canUndo = head != null && head.Author == actor.User && head.Parent != null;
            canRedo = head != null && redoTarget != null && redoTarget.Author == actor.User && redoTarget.Parent == head.Number;
        }
        return new(b.Id, b.Version, b.Final, design, editions, canUndo, canRedo);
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
        var rows = await db.Revisions.AsNoTracking()
            .Where(x => x.SpaceId == actor.Space && x.BookId == id && x.Number > after)
            .OrderBy(x => x.Number).Take(100)
            .Select(x => new { x.Number, x.Author, x.Action, x.Recorded })
            .ToListAsync(ct);
        if (rows.Count == 0) return [];
        var names = await db.MemberDisplayNames(actor.Space, rows.Select(x => x.Author), ct);
        var edition = after > 0
            ? await db.Revisions.AsNoTracking().CountAsync(x => x.SpaceId == actor.Space && x.BookId == id && x.Number <= after && x.Action == "finalize", ct)
            : 0;
        var list = new List<RevisionInfo>(rows.Count);
        foreach (var row in rows)
        {
            int? editionNumber = row.Action == "finalize" ? ++edition : null;
            list.Add(new(row.Number, row.Author, row.Action, row.Recorded, names.GetValueOrDefault(row.Author), editionNumber));
        }
        return list;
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

    internal static async Task ValidatePage(IStore db, Actor actor, Canvas page, CancellationToken ct)
    {
        page.Validate();
        var codes = page.Elements.Select(e => e.Qr).OfType<Guid>().Distinct().ToArray();
        if (codes.Length != 0)
        {
            var stored = codes.Except(db.Qr.Local.Where(c => c.SpaceId == actor.Space && db.Qr.Entry(c).State == EntityState.Added).Select(c => c.Id)).ToArray();
            Require(await Publishing.Publishing.EligibleCodes(db, actor.Space, stored).CountAsync(ct) == stored.Length, "qr.invalid");
        }
        var mediaElements = page.Elements.Where(e => e.Media != null);
        foreach (var kind in new[] { "photo", "video", "audio" })
        {
            var values = mediaElements.Where(e => e.Kind == kind).Select(e => e.Media!.Value);
            if (kind == "audio" && page.Audio is Guid pageAudio) values = values.Append(pageAudio);
            values = values.Concat(page.Elements.SelectMany(e => e.Attachments ?? [])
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
        Design? previous = null, PageEdit? edit = null, Design? fullDesign = null, string[]? pageJson = null, bool syncPages = false, bool isNew = false)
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
                var design = fullDesign ?? Design.Parse(row.Snapshot);
                await Validate(db, actor, design, ct);
                if (preview.HasValue)
                    await LayoutPreview.RequireReady(db, actor, row.BookId, preview.Value, design, clock.GetUtcNow(), ct);
            }
            if (syncPages && fullDesign != null && pageJson != null)
                await SyncAllPages(db, book, fullDesign, pageJson, !isNew, ct);
            book.Stamp(clock.GetUtcNow(), row.Action == "draft");
            var stored = previous != null && edit != null
                ? await RevisionHistory.Compact(db, row, previous, edit.Position, edit.Page, ct) : row;
            db.Revisions.Add(stored with { Recorded = clock.GetUtcNow() });
            // Aggregate meaningful partner notifications only; never notify per routine autosave.
            if (row.Action is "draft" or "finalize" or "reopen")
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
        var design = await load();
        var fullSnapshot = design.Snapshot();
        if (design.Binding != null)
        {
            var (headerJson, pageJson, payloadBytes) = PartitionDesign(design);
            var book = Book.DraftPageBacked(actor.Space, design, headerJson, payloadBytes);
            db.Books.Add(book);
            var row = book.Record(actor.User, operation, "draft", snapshot: fullSnapshot) with { RequestHash = hash };
            return await Commit(book, row, ct, fullDesign: design, pageJson: pageJson, syncPages: true, isNew: true);
        }
        var legacy = Book.Draft(actor.Space, design);
        db.Books.Add(legacy);
        return await Commit(legacy, legacy.Record(actor.User, operation, "draft") with { RequestHash = hash }, ct, fullDesign: design);
    }

    public Task<Receipt> Save(Guid id, BookEdit request, CancellationToken ct) => Save(id, request, null, Operations.Fingerprint(request), ct);
    internal async Task<Receipt> Save(Guid id, BookEdit request, SourceExpectation? source, string hash, CancellationToken ct, CatalogItem? catalog = null)
    {
        if (await Duplicate(id, request.Operation, "save", hash, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        _ = Found(request.Design);
        var currentHeader = Design.Parse(book.Snapshot);
        var resized = (currentHeader.Size != request.Design.Size || currentHeader.Landscape != request.Design.Landscape) &&
            request.Design.Pages is { Length: > 0 };
        var fullSnapshot = request.Design.Snapshot();
        if (request.Design.Binding != null)
        {
            var (headerJson, pageJson, payloadBytes) = PartitionDesign(request.Design);
            var row = book.SavePageBacked(request.Version, actor.User, request.Operation, request.Design, headerJson, fullSnapshot, payloadBytes)
                with { RequestHash = hash };
            return await Commit(book, row, ct, source, resized ? request.LayoutPreview ?? Guid.Empty : null, catalog,
                fullDesign: request.Design, pageJson: pageJson, syncPages: true, isNew: false);
        }
        var legacyRow = book.Save(request.Version, actor.User, request.Operation, request.Design) with { RequestHash = hash };
        return await Commit(book, legacyRow, ct, source, resized ? request.LayoutPreview ?? Guid.Empty : null, catalog, fullDesign: request.Design);
    }

    public Task<Receipt> Page(Guid id, PageEdit request, CancellationToken ct) => Page(id, request, null, Operations.Fingerprint(request), ct);
    internal async Task<Receipt> Page(Guid id, PageEdit request, SourceExpectation? source, string hash, CancellationToken ct)
    {
        Require(request.Page != null);
        if (await Duplicate(id, request.Operation, "save", hash, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        var header = Design.Parse(book.Snapshot);
        if (book.StorageVersion == 1 && header.Binding != null)
            return await PageBounded(book, header, request, source, hash, ct);
        var current = await LoadDesign(db, actor.Space, book, ct);
        var safe = await AvailableDesign(db, actor.Space, current, ct);
        var pages = safe.Pages.Where(x => x.Id != request.Page!.Id).ToList();
        Require(request.Position >= 0 && request.Position <= pages.Count);
        pages.Insert(request.Position, request.Page!);
        var next = safe with { Pages = pages.ToArray() };
        var row = book.Save(request.Version, actor.User, request.Operation, next) with { RequestHash = hash };
        return await Commit(book, row, ct, source, previous: current, edit: request, fullDesign: next);
    }

    private sealed record PageSlotMeta(Guid PageId, int Position, int Width, int Height, Guid? ChapterId, string? CoverSide, Guid? Spread);

    private async Task<Receipt> PageBounded(Book book, Design header, PageEdit request, SourceExpectation? source, string hash, CancellationToken ct)
    {
        var page = request.Page!;
        var binding = header.Binding!;
        book.EnsureEditable(request.Version);
        Require(page.Schema == 2 && page.Details != null, "canvas.upgrade", 409);
        page.Validate();
        var details = page.Details!;
        if (details.ChapterId is Guid chapterId)
            Require(binding.Chapters.Any(c => c.Id == chapterId));

        var existing = await db.BookPages.SingleOrDefaultAsync(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.PageId == page.Id, ct);
        var nextCount = existing == null ? book.PageCount + 1 : book.PageCount;
        Require(nextCount <= 500, "book.limit", 409);
        var maxPos = existing == null ? book.PageCount : book.PageCount - 1;
        Require(request.Position >= 0 && request.Position <= maxPos);

        // Element & group ID uniqueness across this page and all other pages via indexed BookElementKeys/BookPages.
        var elementIds = page.Elements.Select(e => e.Id).ToArray();
        var groupIds = page.Elements.Select(e => e.Style?.Group).OfType<Guid>().Distinct().ToArray();
        var localIds = new HashSet<Guid>(elementIds) { page.Id };
        Require(localIds.Count == elementIds.Length + 1, "canvas.duplicate");
        Require(!groupIds.Any(localIds.Contains));
        var candidateIds = localIds.ToArray();
        foreach (var chunk in candidateIds.Chunk(512))
        {
            Require(!await db.BookPages.AsNoTracking().AnyAsync(p => p.SpaceId == actor.Space && p.BookId == book.Id &&
                p.PageId != page.Id && chunk.Contains(p.PageId), ct), "canvas.duplicate");
            Require(!await db.BookElementKeys.AsNoTracking().AnyAsync(k => k.SpaceId == actor.Space && k.BookId == book.Id &&
                k.PageId != page.Id && chunk.Contains(k.KeyId), ct), "canvas.duplicate");
        }
        foreach (var chunk in groupIds.Chunk(512))
        {
            Require(!await db.BookPages.AsNoTracking().AnyAsync(p => p.SpaceId == actor.Space && p.BookId == book.Id &&
                p.PageId != page.Id && chunk.Contains(p.PageId), ct));
            Require(!await db.BookElementKeys.AsNoTracking().AnyAsync(k => k.SpaceId == actor.Space && k.BookId == book.Id &&
                k.PageId != page.Id && chunk.Contains(k.KeyId), ct));
        }

        var structural = existing == null || existing.Position != request.Position ||
            existing.Spread != details.Spread || existing.Spread != null || details.Spread != null ||
            existing.CoverSide != details.CoverSide || existing.CoverSide != null || details.CoverSide != null;
        if (structural)
            await ValidateStructuralPlacement(book, binding, page, request.Position, ct);

        var newPageJson = JsonSerializer.Serialize(page);
        var oldLen = existing?.CanvasJson.Length ?? 0;
        var commaDelta = existing == null && book.PageCount > 0 ? 1 : 0;
        var nextPayloadBytes = book.PayloadBytes - oldLen + newPageJson.Length + commaDelta;
        Require(nextPayloadBytes <= 4_000_000, "canvas.large", 413);

        var sameSlot = existing != null && existing.Position == request.Position &&
            existing.Width == page.Width && existing.Height == page.Height &&
            existing.Chapter == page.Chapter && existing.CoverSide == details.CoverSide &&
            existing.ChapterId == details.ChapterId && existing.Spread == details.Spread;

        Revision? committed = null;
        await atomic.Run(async () =>
        {
            if (source != null)
                Require(await db.Memories.AnyAsync(x => x.SpaceId == actor.Space && x.Id == source.Id &&
                    x.Deleted == null && x.Version == source.Version, ct), "conflict", 409);
            await ValidatePage(db, actor, page, ct);

            string? revisionSnapshot = null;
            if (sameSlot)
            {
                var checkpoint = await RevisionHistory.FindCheckpoint(db, actor.Space, book.Id, book.Version + 1, ct);
                if (checkpoint > 0)
                {
                    var delta = RevisionHistory.MakePatch(checkpoint, request.Position, page);
                    if (delta.Length < nextPayloadBytes) revisionSnapshot = delta;
                }
            }
            if (revisionSnapshot == null)
            {
                // Explicit checkpoint rollover or structural page change: materialize full checkpoint once.
                var others = await db.BookPages.AsNoTracking()
                    .Where(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.PageId != page.Id)
                    .OrderBy(p => p.Position)
                    .Select(p => p.CanvasJson)
                    .ToListAsync(ct);
                var assembled = new List<Canvas>(others.Count + 1);
                foreach (var raw in others) assembled.Add(JsonSerializer.Deserialize<Canvas>(raw)!);
                assembled.Insert(request.Position, page);
                var full = header with { Pages = assembled.ToArray() };
                revisionSnapshot = full.Snapshot();
                nextPayloadBytes = revisionSnapshot.Length;
            }

            if (existing == null)
            {
                if (request.Position < book.PageCount)
                    await db.BookPages.Where(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.Position >= request.Position)
                        .ExecuteUpdateAsync(u => u.SetProperty(p => p.Position, p => p.Position + 1), ct);
                db.BookPages.Add(new BookPage
                {
                    SpaceId = actor.Space,
                    BookId = book.Id,
                    PageId = page.Id,
                    Position = request.Position,
                    Width = page.Width,
                    Height = page.Height,
                    Chapter = page.Chapter,
                    ChapterId = details.ChapterId,
                    CoverSide = details.CoverSide,
                    Spread = details.Spread,
                    SourceMemory = page.SourceMemory,
                    CanvasJson = newPageJson
                });
            }
            else
            {
                var oldPosition = existing.Position;
                if (request.Position < oldPosition)
                    await db.BookPages.Where(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.PageId != page.Id &&
                        p.Position >= request.Position && p.Position < oldPosition)
                        .ExecuteUpdateAsync(u => u.SetProperty(p => p.Position, p => p.Position + 1), ct);
                else if (request.Position > oldPosition)
                    await db.BookPages.Where(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.PageId != page.Id &&
                        p.Position > oldPosition && p.Position <= request.Position)
                        .ExecuteUpdateAsync(u => u.SetProperty(p => p.Position, p => p.Position - 1), ct);
                existing.Position = request.Position;
                existing.Width = page.Width;
                existing.Height = page.Height;
                existing.Chapter = page.Chapter;
                existing.ChapterId = details.ChapterId;
                existing.CoverSide = details.CoverSide;
                existing.Spread = details.Spread;
                existing.SourceMemory = page.SourceMemory;
                existing.CanvasJson = newPageJson;
            }

            // Diff BookElementKeys for this single page only (0 SQL writes when IDs/groups are unchanged).
            var currentKeys = await db.BookElementKeys
                .Where(k => k.SpaceId == actor.Space && k.BookId == book.Id && k.PageId == page.Id)
                .ToListAsync(ct);
            var desired = new Dictionary<Guid, bool>(elementIds.Length + groupIds.Length);
            foreach (var eid in elementIds) desired[eid] = false;
            foreach (var gid in groupIds) desired[gid] = true;
            foreach (var oldKey in currentKeys)
            {
                if (!desired.TryGetValue(oldKey.KeyId, out var isGroup) || oldKey.IsGroup != isGroup)
                    db.BookElementKeys.Remove(oldKey);
                else
                    desired.Remove(oldKey.KeyId);
            }
            foreach (var (keyId, isGroup) in desired)
                db.BookElementKeys.Add(new BookElementKey { SpaceId = actor.Space, BookId = book.Id, PageId = page.Id, KeyId = keyId, IsGroup = isGroup });

            var row = book.SaveSinglePage(request.Version, actor.User, request.Operation, nextCount, nextPayloadBytes, revisionSnapshot)
                with { RequestHash = hash, Recorded = clock.GetUtcNow() };
            book.Stamp(clock.GetUtcNow(), false);
            db.Revisions.Add(row);
            committed = row;
            return true;
        }, ct);

        await realtime.Publish(new(committed!.SpaceId, committed.BookId, committed.Number, committed.Action), ct);
        return new(committed.BookId, committed.Number);
    }

    private async Task ValidateStructuralPlacement(Book book, Binding binding, Canvas page, int position, CancellationToken ct)
    {
        var meta = await db.BookPages.AsNoTracking()
            .Where(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.PageId != page.Id)
            .OrderBy(p => p.Position)
            .Select(p => new PageSlotMeta(p.PageId, p.Position, p.Width, p.Height, p.ChapterId, p.CoverSide, p.Spread))
            .ToListAsync(ct);
        var details = page.Details!;
        meta.Insert(position, new(page.Id, position, page.Width, page.Height, details.ChapterId, details.CoverSide, details.Spread));
        var spreads = new HashSet<Guid>();
        for (var i = 0; i < meta.Count; i++)
        {
            var slot = meta[i];
            Require(slot.CoverSide == null || slot.Spread == null && slot.ChapterId == null &&
                (slot.CoverSide == "front" ? i == 0 : i == meta.Count - 1));
            if (slot.Spread is Guid pair)
            {
                if (i == 0 || meta[i - 1].Spread != pair)
                {
                    Require(pair != Guid.Empty && spreads.Add(pair) && i + 1 < meta.Count &&
                        meta[i + 1].Spread == pair && slot.Width == meta[i + 1].Width &&
                        slot.Height == meta[i + 1].Height && slot.ChapterId == meta[i + 1].ChapterId);
                }
                else
                {
                    Require(i < 2 || meta[i - 2].Spread != pair);
                    if (slot.PageId == page.Id || meta[i - 1].PageId == page.Id)
                    {
                        Canvas firstPage, secondPage;
                        if (slot.PageId == page.Id)
                        {
                            var siblingJson = Found(await db.BookPages.AsNoTracking()
                                .Where(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.PageId == meta[i - 1].PageId)
                                .Select(p => p.CanvasJson).SingleOrDefaultAsync(ct));
                            firstPage = JsonSerializer.Deserialize<Canvas>(siblingJson)!;
                            secondPage = page;
                        }
                        else
                        {
                            var siblingJson = Found(await db.BookPages.AsNoTracking()
                                .Where(p => p.SpaceId == actor.Space && p.BookId == book.Id && p.PageId == slot.PageId)
                                .Select(p => p.CanvasJson).SingleOrDefaultAsync(ct));
                            firstPage = page;
                            secondPage = JsonSerializer.Deserialize<Canvas>(siblingJson)!;
                        }
                        var first = firstPage.Elements.SingleOrDefault(e => e.Panorama);
                        var second = secondPage.Elements.SingleOrDefault(e => e.Panorama);
                        Require(first == null && second == null ||
                            first != null && second != null && first.Media == second.Media &&
                            first.Style == second.Style && first.Print == second.Print &&
                            first.X == (binding.Direction == "rtl" ? -secondPage.Width : 0) &&
                            second.X == (binding.Direction == "rtl" ? 0 : -secondPage.Width));
                    }
                }
            }
        }
    }

    public async Task<Receipt> Change(Guid id, string action, Transition request, CancellationToken ct)
    {
        var hash = Operations.Fingerprint(request);
        if (await Duplicate(id, request.Operation, action, hash, ct) is { } prior) return prior;
        var book = await Load(id, ct);
        if (action is "reopen" or "finalize")
        {
            var fullDesign = await LoadDesign(db, actor.Space, book, ct);
            var fullSnapshot = fullDesign.Snapshot();
            return await Commit(book, book.ChangeState(request.Version, actor.User, request.Operation, action == "finalize", fullSnapshot) with { RequestHash = hash }, ct, fullDesign: fullDesign);
        }
        var history = db.Revisions.Where(x => x.SpaceId == actor.Space && x.BookId == id);
        var head = await history.SingleAsync(x => x.Number == book.Cursor, ct);
        var number = action == "redo" ? book.Redo : head.Parent;
        Require(number != null, "history.conflict", 409);
        var target = Found(await history.SingleOrDefaultAsync(x => x.Number == number, ct));
        Design restoredDesign;
        if (RevisionHistory.IsPatch(target.Snapshot))
        {
            restoredDesign = await RevisionHistory.Read(db, actor.Space, id, target.Number, target.Snapshot, ct);
            target = target with { Snapshot = restoredDesign.Snapshot() };
        }
        else restoredDesign = Design.Parse(target.Snapshot);
        var upgraded = restoredDesign.Binding == null && Design.Parse(book.Snapshot).Binding != null
            ? restoredDesign.UpgradeLegacy() : restoredDesign;
        if (upgraded.Binding != null)
        {
            var (headerJson, pageJson, payloadBytes) = PartitionDesign(upgraded);
            var navRow = book.Navigate(request.Version, actor.User, request.Operation, head, target, action == "redo", headerJson, restoredDesign, payloadBytes)
                with { RequestHash = hash };
            return await Commit(book, navRow, ct, fullDesign: upgraded, pageJson: pageJson, syncPages: true, isNew: false);
        }
        return await Commit(book, book.Navigate(request.Version, actor.User, request.Operation, head, target, action == "redo") with { RequestHash = hash }, ct, fullDesign: upgraded);
    }
}
