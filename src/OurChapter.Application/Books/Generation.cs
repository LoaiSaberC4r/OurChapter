using System.Text.Json;
using System.Globalization;
using OurChapter.Application.Library;
namespace OurChapter.Application.Books;

// Each entry is a placement. An absent photo list selects the whole memory.
public sealed record Placement(Selection? Memory, Selection[]? Photos = null, Guid[]? Exclude = null);
public sealed record Generate(Guid Operation, string Title, string Strategy, Guid[]? Memories = null, int? Year = null,
    int? Month = null, Guid? Category = null, DateOnly? From = null, DateOnly? Until = null, string Group = "chronological",
    string[]? Styles = null, string Size = "A4", bool Landscape = false, Guid? Theme = null, Guid? Book = null, int? Version = null,
    string? Change = null, Guid? Page = null, string? Chapter = null, Placement[]? Placements = null,
    Guid? Cover = null, string? Language = null, string? Description = null, string? Dedication = null, Guid? Template = null,
    Guid? ChapterId = null) : ICommand;
public sealed record AcceptProposal(Guid Job, Guid Operation, int Index, Guid? Book = null) : ICommand;
public sealed record Proposal(string Style, Design Design, Warning[] Warnings);
public sealed record Proposals(Selection[] Sources, Selection[] Media, Proposal[] Choices);
public sealed record GenerationLimits(int MaximumProposals);
public sealed record GenerationPreview(int Memories, int[] Pages, Selection[] Sources);

public sealed class GenerationValidator : AbstractValidator<Generate>
{
    public GenerationValidator()
    {
        RuleFor(x => x.Operation).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Size).Must(x => x is "A4" or "A5" or "square");
        RuleFor(x => x.Group).Must(x => x is "year" or "month" or "category" or "location" or "chronological" or "manual");
        RuleFor(x => x.Styles).Must(x => x == null || x.Length is > 0 and <= 3 && x.Distinct().Count() == x.Length &&
            x.All(s => s is "balanced" or "compact" or "photoFirst" or "storyFirst"));
        RuleFor(x => x.Memories).Must(ids => ids == null || ids.Length is > 0 and <= 500 && !ids.Contains(Guid.Empty));
        RuleFor(x => x.Placements).Must((x, list) => list == null || x.Strategy == "ordered" &&
            list.Length is > 0 and <= 500 && list.All(p => p != null && (p.Memory != null || p.Photos is { Length: > 0 }) &&
            (p.Photos == null || p.Photos.Length is > 0 and <= 100 && p.Photos.All(a => a != null && a.Version > 0)) &&
            (p.Exclude?.Length ?? 0) <= 100));
        RuleFor(x => x.Strategy).Must((x, strategy) => strategy switch
        {
            "ordered" => x.Placements != null && x.Memories == null,
            "year" => x.Year is >= 1 and <= 9999,
            "month" => x.Year is >= 1 and <= 9999 && x.Month is >= 1 and <= 12,
            "category" => x.Category.HasValue,
            "dateRange" => x.From <= x.Until,
            "anniversary" => x.From.HasValue,
            "selectedMemories" => x.Memories != null,
            "completeJourney" or "favorites" => true,
            _ => false
        });
        RuleFor(x => x.Change).Must((r, change) => r.Book.HasValue ? r.Version > 0 && (change switch
        {
            "cover" or "layout" => true,
            "theme" => r.Theme.HasValue,
            "page" or "photos" => r.Page.HasValue,
            "chapter" => r.ChapterId.HasValue || !string.IsNullOrWhiteSpace(r.Chapter),
            _ => false
        }) : change == null);
    }
}

public sealed class Generation(IStore db, Actor actor, Operations operations, TimeProvider clock, GenerationLimits limits, IRealtime? realtime = null)
    : IHandler<Generate, Receipt>, IHandler<AcceptProposal, Receipt>
{
    public async Task<Receipt> Handle(Generate input, CancellationToken ct)
    {
        Require((input.Styles?.Length ?? 1) <= limits.MaximumProposals);
        var (row, replay) = await operations.Start(input.Operation, "generation", input, ct, true, TimeSpan.FromDays(1));
        if (!replay)
        {
            if (input.Book.HasValue) await Editable(input, ct);
            operations.Enqueue(row);
        }
        return new(row.Id);
    }
    private async Task<Book> Editable(Generate input, CancellationToken ct)
    {
        var book = Found(await db.Books.SingleOrDefaultAsync(b => b.Id == input.Book && b.SpaceId == actor.Space && b.Deleted == null, ct));
        book.Expect(input.Version ?? 0);
        Require(!book.Final, "book.state", 409);
        return book;
    }

    public async Task<Proposals> Compose(Generate r, CancellationToken ct)
    {
        var space = actor.Space;
        Require((r.Styles?.Length ?? 1) <= limits.MaximumProposals);
        var currentBook = r.Book.HasValue ? await Editable(r, ct) : null;
        var current = currentBook != null
            ? await Studio.AvailableDesign(db, space, await Studio.LoadDesign(db, space, currentBook, ct), ct)
            : null;
        var needsMemories = !r.Book.HasValue || r.Change == "photos" || (r.Change == "cover" && !r.Cover.HasValue);
        var ids = r.Placements?.Select(p => p.Memory?.Id).OfType<Guid>().Distinct().ToArray() ?? r.Memories?.Distinct().ToArray() ?? [];
        var selected = new List<Memory>();
        if (needsMemories || ids.Length > 0 || r.Placements != null)
        {
            var memories = db.Memories.Where(m => m.SpaceId == space && m.Deleted == null);
            memories = r.Strategy switch
            {
                "year" => memories.Where(m => m.Date.Year == r.Year),
                "month" => memories.Where(m => m.Date.Year == r.Year && m.Date.Month == r.Month),
                "dateRange" => memories.Where(m => m.Date >= r.From && m.Date <= r.Until),
                "anniversary" => memories.Where(m => m.Date.Month == r.From!.Value.Month && m.Date.Day == r.From.Value.Day),
                "category" => memories.Where(m => m.Categories.Any(c => c.CategoryId == r.Category &&
                    db.Categories.Any(a => a.Id == c.CategoryId && a.SpaceId == space && !a.Hidden && a.Deleted == null))),
                "favorites" => memories.Where(m => db.Interactions.Any(i => i.Target == m.Id && i.Resource == "memory" &&
                    i.SpaceId == space && (i.Kind == "shared-favorite" || i.Kind == "favorite" && i.UserId == actor.User))),
                "selectedMemories" or "ordered" => memories.Where(m => ids.Contains(m.Id)),
                "completeJourney" => memories,
                _ => throw new Rule("invalid")
            };
            selected = await memories.OrderBy(m => m.Date).ThenBy(m => m.Id).Take(501)
                .Include(m => m.Photos).ToListAsync(ct);
            var selectedIds = selected.Select(m => m.Id).ToArray();
            if (selectedIds.Length > 0)
                await db.Memories.Where(m => m.SpaceId == space && selectedIds.Contains(m.Id)).Include(m => m.Categories).LoadAsync(ct);
            if (r.Placements != null)
                Require(selected.Count == ids.Length, "missing", 404);
            else if (needsMemories)
                Require(selected.Count > 0 && (r.Strategy != "selectedMemories" || selected.Count == ids.Length), "missing", 404);
            else if (r.Strategy == "selectedMemories")
                Require(selected.Count == ids.Length, "missing", 404);
            Require(selected.Count <= 500, "book.limit", 409);
            if (r.Group == "manual") selected = selected.OrderBy(m => Array.IndexOf(ids, m.Id)).ToList();
        }
        var categories = selected.SelectMany(m => m.Categories.Select(c => c.CategoryId)).Distinct().ToArray();
        var labels = categories.Length == 0
            ? new Dictionary<Guid, string>()
            : await db.Categories.Where(c => c.SpaceId == space && categories.Contains(c.Id) && c.Deleted == null && !c.Hidden)
                .ToDictionaryAsync(c => c.Id, c => actor.Language == "ar" ? c.Arabic ?? c.Name : c.Name, ct);
        var orderedPhotoIds = r.Placements == null
            ? selected.SelectMany(m => m.Photos.Select(p => p.AssetId)).Distinct().ToArray()
            : OrderedPhotos(r.Placements, selected);
        var requiredPhotoIds = r.Cover.HasValue ? orderedPhotoIds.Append(r.Cover.Value).Distinct().ToArray() : orderedPhotoIds;
        var photos = requiredPhotoIds.Length == 0
            ? new Dictionary<Guid, Asset>()
            : await db.Assets.AsNoTracking().Where(a => a.SpaceId == space && a.Scope == "shared" && a.Kind == "photo" &&
                a.Deleted == null && a.State == "ready" && requiredPhotoIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        Require(photos.Count == requiredPhotoIds.Length, "media.unavailable", 404);
        if (r.Placements != null)
            Require(r.Placements.SelectMany(p => p.Photos ?? []).All(a => photos[a.Id].Version == a.Version), "proposal.stale", 409);
        var template = r.Template == null ? null : Found(await db.Catalog.AsNoTracking().SingleOrDefaultAsync(c =>
            c.Id == r.Template && c.Published && c.Kind == "template", ct));
        Palette? palette = null;
        if (r.Theme.HasValue)
        {
            var json = Found(await db.Catalog.Where(c => c.Id == r.Theme && c.Kind == "theme" && c.Published).Select(c => c.Definition).SingleOrDefaultAsync(ct));
            palette = JsonSerializer.Deserialize<Palette>(json, JsonSerializerOptions.Web);
        }
        var proposals = new List<Proposal>();
        foreach (var style in r.Styles ?? ["balanced"])
        {
            ct.ThrowIfCancellationRequested();
            var design = Composer.Build(r, selected, labels, photos, style, r.Language ?? actor.Language, palette, current, orderedPhotoIds);
            if (template != null)
                design = design with { Template = $"{template.Id}/{template.Version}", Pages = design.Pages.Select(p =>
                    p.Details?.CoverSide != null ? p : Layouts.Bind(p, Found(template.Definition))).ToArray() };
            await Studio.Validate(db, actor, design, ct);
            proposals.Add(new(style, design, await Quality(design, ct)));
        }
        var references = proposals.SelectMany(p => p.Design.MediaIds()).Distinct().ToArray();
        var media = await db.Assets.Where(a => a.SpaceId == space && a.Scope == "shared" && a.State == "ready" &&
            a.Deleted == null && references.Contains(a.Id)).Select(a => new Selection(a.Id, a.Version)).ToArrayAsync(ct);
        Require(media.Length == references.Length, "media.unavailable", 404);
        return new(selected.Select(m => new Selection(m.Id, m.Version)).ToArray(), media, proposals.ToArray());
    }
    private static Guid[] OrderedPhotos(Placement[] placements, List<Memory> selected)
    {
        var byId = selected.ToDictionary(m => m.Id);
        var ordered = new List<Guid>();
        var seen = new HashSet<Guid>();
        void Add(Guid id) { if (seen.Add(id)) ordered.Add(id); }
        foreach (var p in placements)
        {
            if (p.Memory is { } source)
            {
                var memory = Found(byId.GetValueOrDefault(source.Id));
                Require(source.Version == memory.Version, "proposal.stale", 409);
                var members = memory.Photos.OrderByDescending(a => a.AssetId == memory.Primary).ThenBy(a => a.Position).Select(a => a.AssetId).ToList();
                var memberSet = members.ToHashSet();
                Require((p.Exclude ?? []).All(memberSet.Contains), "media.unavailable", 404);
                var excluded = (p.Exclude ?? []).ToHashSet();
                var remaining = members.Where(id => !excluded.Contains(id)).ToList();
                Require(remaining.Count > 0 && (p.Photos == null || p.Photos.All(a => memberSet.Contains(a.Id) && !excluded.Contains(a.Id))), "media.unavailable", 404);
                foreach (var id in p.Photos?.Select(a => a.Id) ?? remaining) Add(id);
            }
            else
            {
                Require(p.Exclude == null && p.Photos != null);
                foreach (var a in p.Photos!) Add(a.Id);
            }
        }
        return ordered.ToArray();
    }
    public Task<List<Guid>> Pending(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return (from o in operations.Mine
                join j in db.Jobs.AsNoTracking() on o.Id equals j.Target
                where o.Kind == "generation" && o.Expires > now && o.Result == null
                      && j.Kind == "generation" && j.SpaceId == actor.Space && j.UserId == actor.User
                      && !j.Cancelled && !j.CancelRequested && !j.Failed
                orderby o.Created descending
                select o.Id).Take(20).ToListAsync(ct);
    }

    public async Task<Warning[]> Quality(Design design, CancellationToken ct)
    {
        var warnings = new List<Warning>();
        var ids = design.MediaIds().ToArray();
        var assets = await db.Assets.Where(a => a.SpaceId == actor.Space && a.Scope == "shared" && a.Deleted == null &&
            a.State == "ready" && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        foreach (var id in ids.Except(assets.Keys)) warnings.Add(new("media.missing", id));
        var (w, h) = design.Size switch { "A5" => (148, 210), "square" => (210, 210), _ => (210, 297) };
        if (design.Landscape) (w, h) = (h, w);
        var idsQr = design.Pages.SelectMany(p => p.Elements).Select(e => e.Qr).OfType<Guid>().Distinct().ToArray();
        var eligible = idsQr.Length == 0 ? new HashSet<Guid>() :
            await Publishing.Publishing.EligibleCodes(db, actor.Space, idsQr).Select(q => q.Id).ToHashSetAsync(ct);
        foreach (var page in design.Pages)
        {
            var scale = Math.Min((double)w / page.Width, (double)h / page.Height);
            foreach (var e in page.Elements)
            {
                if (!e.Panorama && (e.X < 0 || e.Y < 0 || e.X + e.Width > page.Width || e.Y + e.Height > page.Height))
                    warnings.Add(new("canvas.bounds", e.Id));
                if (e.Kind == "placeholder") warnings.Add(new("media.missing", e.Id));
                if (e.Qr is Guid qr && (!eligible.Contains(qr) || e.Print && e.Width * scale < 25))
                    warnings.Add(new("qr.invalid", e.Id));
                if (e.Text is { } value && value.Any(c => c is >= '\u0600' and <= '\u06ff') && value.Any(char.IsAsciiLetter))
                    warnings.Add(new("text.mixedDirection", e.Id));
                if (e.Kind == "photo" && assets.TryGetValue(e.Media!.Value, out var a) &&
                    (e.Style?.Fit == "cover" ? Math.Min(a.Width / (e.Width * scale), a.Height / (e.Height * scale)) : Math.Max(a.Width / (e.Width * scale), a.Height / (e.Height * scale))) * 25.4 / (e.Style?.Zoom ?? 1) < 300)
                    warnings.Add(new("print.resolution", e.Id));
                if (e.Kind == "text" && e.Text is string text && Composer.Split(text, e.Width, e.Height, e.FontSize).Skip(1).Any())
                    warnings.Add(new("text.overflow", e.Id));
                if (!e.Panorama && e.Kind is "photo" or "text" && page.Elements.Any(other => !other.Panorama && other.Id != e.Id && other.Layer <= e.Layer && other.Kind is "photo" or "text" &&
                    other.X < e.X + e.Width && other.X + other.Width > e.X && other.Y < e.Y + e.Height && other.Y + other.Height > e.Y))
                    warnings.Add(new("canvas.overlap", e.Id));
            }
        }
        return warnings.ToArray();
    }

    public async Task Check(Operation row, Proposals proposals, CancellationToken ct)
    {
        Require(row.Expires > clock.GetUtcNow(), "proposal.expired", 409);
        var spec = JsonSerializer.Deserialize<Generate>(row.Parameters!)!;
        if (spec.Template != null || spec.Theme != null)
            Require(await db.Catalog.CountAsync(c => c.Published && (c.Id == spec.Template || c.Id == spec.Theme), ct)
                == (spec.Template != null ? 1 : 0) + (spec.Theme != null ? 1 : 0), "proposal.stale", 409);
        if (spec.Book.HasValue && row.Result == null) await Editable(spec, ct);
        var ids = proposals.Sources.Select(s => s.Id).ToArray();
        var assets = proposals.Media.Select(s => s.Id).ToArray();
        var visible = ids.Length == 0 ? new Dictionary<Guid, int>() :
            await db.Memories.Where(m => m.SpaceId == actor.Space && m.Deleted == null && ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Version, ct);
        var media = assets.Length == 0 ? new Dictionary<Guid, int>() :
            await db.Assets.Where(a => a.SpaceId == actor.Space && a.Scope == "shared" && a.State == "ready" &&
                a.Deleted == null && assets.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Version, ct);
        Require(proposals.Sources.All(x => visible.GetValueOrDefault(x.Id) == x.Version) &&
            proposals.Media.All(x => media.GetValueOrDefault(x.Id) == x.Version), "proposal.stale", 409);
    }
    public async Task<Proposals> Read(Guid id, CancellationToken ct)
    {
        var row = await operations.Get(id, "generation", ct);
        var result = JsonSerializer.Deserialize<Proposals>(Found(row.Output))!;
        await Check(row, result, ct);
        return result;
    }
    public async Task<Receipt> Handle(AcceptProposal input, CancellationToken ct)
    {
        var (receipt, replay) = await operations.Start(input.Operation, "accept", input, ct);
        if (replay) return new(receipt.Result!.Value, receipt.ResultVersion!.Value);
        var row = await operations.Get(input.Job, "generation", ct);
        Require(row.Result == null && row.Output != null, "conflict", 409);
        var spec = JsonSerializer.Deserialize<Generate>(row.Parameters!)!;
        Require(input.Book == spec.Book);
        var proposals = await Read(input.Job, ct);
        Require(input.Index >= 0 && input.Index < proposals.Choices.Length);
        var design = proposals.Choices[input.Index].Design;
        await Studio.Validate(db, actor, design, ct);
        var fullSnapshot = design.Snapshot();
        Book book;
        Revision revision;
        if (design.Binding != null)
        {
            var (headerJson, pageJson, payloadBytes) = Studio.PartitionDesign(design);
            if (spec.Book.HasValue)
            {
                book = await Editable(spec, ct);
                revision = book.SavePageBacked(spec.Version!.Value, actor.User, input.Operation, design, headerJson, fullSnapshot, payloadBytes);
                await Studio.SyncAllPages(db, book, design, pageJson, true, ct);
            }
            else
            {
                book = Book.DraftPageBacked(actor.Space, design, headerJson, payloadBytes);
                db.Books.Add(book);
                revision = book.Record(actor.User, input.Operation, "draft", snapshot: fullSnapshot);
                await Studio.SyncAllPages(db, book, design, pageJson, false, ct);
            }
        }
        else
        {
            book = spec.Book.HasValue ? await Editable(spec, ct) : Book.Draft(actor.Space, design);
            if (!spec.Book.HasValue) db.Books.Add(book);
            revision = spec.Book.HasValue ? book.Save(spec.Version!.Value, actor.User, input.Operation, design)
                : book.Record(actor.User, input.Operation, "draft");
        }
        book.Stamp(clock.GetUtcNow(), !spec.Book.HasValue);
        db.Revisions.Add(revision with { RequestHash = receipt.Fingerprint, Recorded = clock.GetUtcNow() });
        await Journey.Activity.Partner(db, actor, "book", book.Id, clock.GetUtcNow(), ct);
        row.Finish(book.Id, book.Version);
        receipt.Finish(book.Id, book.Version);
        if (realtime != null)
            await realtime.Publish(new(book.SpaceId, book.Id, book.Version, spec.Book.HasValue ? "save" : "draft"), ct);
        return new(book.Id, book.Version);
    }
}
