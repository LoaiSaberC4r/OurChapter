namespace OurChapter.Application.Library;

public sealed record SaveMemory(Guid? Id, int Version, MemoryContent Content, Guid? Operation = null) : ICommand;
public sealed class MemoryValidator : AbstractValidator<SaveMemory>
{
    public MemoryValidator()
    {
        RuleFor(x => x.Content).NotNull();
        RuleFor(x => x.Content.Title).NotEmpty().MaximumLength(200).When(x => x.Content != null);
    }
}
public sealed record Explore(string? Search = null, Guid? Category = null, string? Tag = null, string? Location = null,
    DateOnly? From = null, DateOnly? Until = null, int Offset = 0, int Limit = 30, string View = "gallery", Guid? Creator = null, string? Sort = null, bool Favorites = false,
    Guid[]? Categories = null, Guid[]? Tags = null, bool AllCategories = false, bool AllTags = false,
    DateTimeOffset? ModifiedFrom = null, DateTimeOffset? ModifiedUntil = null, string? MediaType = null,
    string? Favorite = null, Guid? Book = null, Guid? After = null) : IQuery;
public sealed record CategorySummary(Guid Id, string Name, string? Icon = null, string? Color = null, bool Hidden = false);
public sealed record Engagement(Guid? Personal, Guid? Shared, Guid? ReactionId, int? ReactionVersion,
    string? Reaction, int Comments, Dictionary<string, int> Reactions);
public sealed record MemoryCard(Guid Id, string Title, DateOnly Date, Guid Primary, string? Location, int Version, CategorySummary[]? Categories = null,
    Engagement? Social = null, string? Description = null, Guid[]? Extras = null, string[]? Links = null,
    double? Latitude = null, double? Longitude = null);
public sealed record MemoryView(Guid Id, int Version, MemoryContent Content, Guid? Creator = null, Guid? LastEditor = null, DateTimeOffset? Created = null, DateTimeOffset? Updated = null,
    string? CreatorName = null, string? LastEditorName = null, CategorySummary[]? CategorySummaries = null, AssetInfo[]? ExtraMedia = null, Engagement? Social = null);

public sealed class Memories(IStore db, Actor actor, TimeProvider clock, Operations operations) : IHandler<SaveMemory, Receipt>, IHandler<Explore, Page<MemoryCard>>
{
    public IQueryable<Memory> Visible() => db.Memories.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    public async Task<Receipt> Handle(SaveMemory request, CancellationToken ct)
    {
        Operation? operationRow = null;
        if (request.Id == null && request.Operation is Guid opKey)
        {
            var (row, replay) = await operations.Start(opKey, "memory", request.Content, ct);
            if (replay) return new(row.Result!.Value, row.ResultVersion!.Value);
            operationRow = row;
        }
        var data = request.Content;
        data.Validate();
        await Assets.RequireReady(db, actor.Space, data.Photos, "photo", ct);
        await Assets.RequireReady(db, actor.Space, data.Extras ?? [], null, ct);
        Require(await db.Categories.CountAsync(x => x.SpaceId == actor.Space && x.Deleted == null && data.Categories.Contains(x.Id), ct) == data.Categories.Length, "categories.invalid");
        Memory item;
        if (request.Id == null)
        {
            item = Memory.Create(actor.Space, data);
            db.Memories.Add(item);
        }
        else
        {
            item = Found(await Visible().Include(x => x.Categories).Include(x => x.Photos).SingleOrDefaultAsync(x => x.Id == request.Id, ct));
            item.Edit(request.Version, data);
        }
        await TagManager.Sync(db, item, actor.User, clock.GetUtcNow(), ct);
        await Journey.Activity.Partner(db, actor, "memory", item.Id, clock.GetUtcNow(), ct);
        item.Record(actor.User, clock.GetUtcNow(), request.Id == null);
        operationRow?.Finish(item.Id, item.Version);
        return new(item.Id, item.Version);
    }
    public async Task<MemoryView> Get(Guid id, CancellationToken ct)
    {
        var isArabic = actor.Language == "ar";
        var x = Found(await Visible().AsNoTracking().Include(x => x.Categories).Include(x => x.Photos).SingleOrDefaultAsync(x => x.Id == id, ct));
        var categoryIds = x.Categories.Select(c => c.CategoryId).Distinct().ToArray();
        var categorySummaries = categoryIds.Length == 0
            ? []
            : await db.Categories.AsNoTracking()
                .Where(c => c.SpaceId == actor.Space && c.Deleted == null && categoryIds.Contains(c.Id))
                .OrderBy(c => c.Position).ThenBy(c => c.Id)
                .Select(c => new CategorySummary(c.Id, isArabic ? c.Arabic ?? c.Name : c.Name, c.Icon, c.Color, c.Hidden))
                .ToArrayAsync(ct);
        var extraIds = x.Extras.Distinct().ToArray();
        AssetInfo[] extraMedia = [];
        if (extraIds.Length > 0)
        {
            var foundExtras = await db.Assets.AsNoTracking()
                .Where(a => a.SpaceId == actor.Space && a.Scope == "shared" && a.State == "ready" && a.Deleted == null && extraIds.Contains(a.Id))
                .Select(a => new AssetInfo(a.Id, a.Scope, a.Mime, a.Kind, a.Size, a.Width, a.Height, a.Version, a.Seconds, a.Voice, a.Captured, a.Created))
                .ToDictionaryAsync(a => a.Id, ct);
            extraMedia = x.Extras.Where(foundExtras.ContainsKey).Select(e => foundExtras[e]).ToArray();
        }
        var actorIds = new[] { x.Creator, x.LastEditor }.OfType<Guid>().Distinct().ToArray();
        var names = await db.MemberDisplayNames(actor.Space, actorIds, ct);
        return new(
            x.Id,
            x.Version,
            new(x.Title, x.Date, x.Photos.OrderBy(p => p.Position).ThenBy(p => p.AssetId).Select(p => p.AssetId).ToArray(),
                x.Categories.Select(c => c.CategoryId).ToArray(), x.Primary, x.Description, x.Location, x.Tags, x.Extras, x.Links, x.Latitude, x.Longitude),
            x.Creator,
            x.LastEditor,
            x.Created,
            x.Updated,
            x.Creator is Guid creatorId ? names.GetValueOrDefault(creatorId) : null,
            x.LastEditor is Guid editorId ? names.GetValueOrDefault(editorId) : null,
            categorySummaries,
            extraMedia, (await Summaries([id], ct))[id]);
    }

    private async Task<Dictionary<Guid, Engagement>> Summaries(Guid[] ids, CancellationToken ct)
    {
        var rows = db.Interactions.AsNoTracking().Where(i => i.SpaceId == actor.Space && i.Resource == "memory" &&
            ids.Contains(i.Target) && (i.Kind != "favorite" || i.UserId == actor.User));
        var counts = await rows.Where(i => i.Kind == "comment" && i.Body != null)
            .GroupBy(i => i.Target).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var badges = (await rows.Where(i => i.Kind != "comment")
            .Select(i => new { i.Target, i.Kind, i.Id, i.Body, i.UserId, i.Version }).ToListAsync(ct)).ToLookup(i => i.Target);
        return ids.ToDictionary(id => id, id =>
        {
            var group = badges[id];
            var reactions = group.Where(i => i.Kind == "reaction" && i.Body != null).ToArray();
            var mine = reactions.FirstOrDefault(i => i.UserId == actor.User);
            return new Engagement(group.FirstOrDefault(i => i.Kind == "favorite")?.Id,
                group.FirstOrDefault(i => i.Kind == "shared-favorite")?.Id, mine?.Id, mine?.Version, mine?.Body,
                counts.GetValueOrDefault(id), reactions.GroupBy(i => i.Body!).ToDictionary(g => g.Key, g => g.Count()));
        });
    }
    public async Task<Page<MemoryCard>> Handle(Explore filter, CancellationToken ct)
    {
        Require(filter.Offset >= 0 && filter.Limit is >= 1 and <= 100 && filter.View is "gallery" or "timeline" or "category" or "book");
        Require(!(filter.From > filter.Until || filter.ModifiedFrom > filter.ModifiedUntil), "range.invalid");
        Require(filter.MediaType is null or "photo" or "audio" or "video" or "attachment" or "voice");
        var q = Visible().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            q = q.Where(x => x.Title.Contains(term) || x.Description != null && x.Description.Contains(term));
        }
        if (!string.IsNullOrWhiteSpace(filter.Location)) q = q.Where(x => x.Location == filter.Location.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Tag))
        {
            var tag = filter.Tag.Trim();
            var tagKey = SearchText.Key(tag);
            q = q.Where(x => x.Tags.Contains(tag) ||
                (tagKey.Length > 0 && db.MemoryTags.Any(mt => mt.SpaceId == actor.Space && mt.MemoryId == x.Id &&
                    db.Tags.Any(t => t.SpaceId == actor.Space && t.Id == mt.TagId && t.Normalized == tagKey))));
        }
        if (filter.Creator != null) q = q.Where(x => x.Creator == filter.Creator);
        if (filter.Favorites) q = q.Where(x => db.Interactions.Any(i => i.SpaceId == actor.Space && i.Resource == "memory" && i.Target == x.Id &&
            (i.Kind == "shared-favorite" || i.Kind == "favorite" && i.UserId == actor.User)));
        if (filter.Category != null || filter.View == "category")
            q = q.Where(x => x.Categories.Any(c => (filter.Category == null || c.CategoryId == filter.Category) &&
                db.Categories.Any(a => a.Id == c.CategoryId && !a.Hidden && a.Deleted == null)));
        if (filter.From != null) q = q.Where(x => x.Date >= filter.From);
        if (filter.Until != null) q = q.Where(x => x.Date <= filter.Until);
        Require(filter.Categories?.Length is null or <= 100 && filter.Tags?.Length is null or <= 100);
        if (filter.Categories is { Length: > 0 })
        {
            var ids = filter.Categories.Distinct().ToArray();
            var needed = filter.AllCategories ? ids.Length : 1;
            q = q.Where(x => x.Categories.Count(c => ids.Contains(c.CategoryId) && db.Categories.Any(a =>
                a.Id == c.CategoryId && a.SpaceId == actor.Space && !a.Hidden && a.Deleted == null)) >= needed);
        }
        if (filter.Tags is { Length: > 0 })
        {
            var ids = filter.Tags.Distinct().ToArray();
            var needed = filter.AllTags ? ids.Length : 1;
            q = q.Where(x => db.MemoryTags.Count(t => t.SpaceId == actor.Space && t.MemoryId == x.Id && ids.Contains(t.TagId)) >= needed);
        }
        if (filter.ModifiedFrom.HasValue) q = q.Where(x => x.Updated >= filter.ModifiedFrom);
        if (filter.ModifiedUntil.HasValue) q = q.Where(x => x.Updated <= filter.ModifiedUntil);
        if (filter.Favorite != null)
        {
            Require(filter.Favorite is "shared" or "personal");
            q = q.Where(x => db.Interactions.Any(i => i.SpaceId == actor.Space && i.Resource == "memory" && i.Target == x.Id &&
                (filter.Favorite == "shared" ? i.Kind == "shared-favorite" : i.Kind == "favorite" && i.UserId == actor.User)));
        }
        if (filter.MediaType != null && filter.MediaType != "photo")
            q = q.Where(x => db.Assets.Any(a => a.SpaceId == actor.Space && a.Scope == "shared" && a.State == "ready" &&
                a.Deleted == null && (filter.MediaType == "voice" ? a.Voice : a.Kind == filter.MediaType) && x.Extras.Contains(a.Id)));
        if (filter.Book.HasValue)
        {
            var book = Found(await db.Books.Where(b => b.Id == filter.Book && b.SpaceId == actor.Space && b.Deleted == null)
                .Select(b => new { b.StorageVersion, b.Snapshot }).SingleOrDefaultAsync(ct));
            var sources = book.StorageVersion == 1
                ? await db.BookPages.AsNoTracking().Where(p => p.SpaceId == actor.Space && p.BookId == filter.Book && p.SourceMemory != null)
                    .Select(p => p.SourceMemory!.Value).Distinct().ToArrayAsync(ct)
                : Design.Parse(book.Snapshot).Pages.Select(p => p.SourceMemory).OfType<Guid>().Distinct().ToArray();
            q = q.Where(x => sources.Contains(x.Id));
        }
        if (filter.After is Guid cursor)
        {
            Require(filter.Offset == 0 && filter.Sort is null or "newest" or "oldest");
            var pivot = Found(await q.Where(x => x.Id == cursor).Select(x => new { x.Date }).SingleOrDefaultAsync(ct));
            q = filter.View == "book" || filter.Sort == "oldest"
                ? q.Where(x => x.Date > pivot.Date || x.Date == pivot.Date && x.Id.CompareTo(cursor) > 0)
                : q.Where(x => x.Date < pivot.Date || x.Date == pivot.Date && x.Id.CompareTo(cursor) < 0);
        }
        var ordered = (filter.View == "book" ? "oldest" : filter.Sort) switch
        {
            null or "newest" => q.OrderByDescending(x => x.Date),
            "oldest" => q.OrderBy(x => x.Date),
            "title" => q.OrderBy(x => x.Title),
            "created" => q.OrderByDescending(x => x.Created),
            _ => throw new Rule("sort.invalid")
        };
        var stable = filter.View != "book" && filter.Sort is null or "newest" ? ordered.ThenByDescending(x => x.Id) : ordered.ThenBy(x => x.Id);
        var rows = await stable
            .Skip(filter.Offset).Take(filter.Limit).Select(x => new MemoryCard(x.Id, x.Title, x.Date, x.Primary, x.Location, x.Version,
                null, null, filter.View == "book" ? x.Description : null, filter.View == "book" ? x.Extras : null,
                filter.View == "book" ? x.Links : null, x.Latitude, x.Longitude)).ToListAsync(ct);
        if (rows.Count > 0)
        {
            var isArabic = actor.Language == "ar";
            var memoryIds = rows.Select(x => x.Id).ToArray();
            var categoryRows = await (
                from m in db.Memories.AsNoTracking()
                where m.SpaceId == actor.Space && memoryIds.Contains(m.Id)
                from mc in m.Categories
                join c in db.Categories.AsNoTracking() on mc.CategoryId equals c.Id
                where c.SpaceId == actor.Space && c.Deleted == null && m.Deleted == null
                orderby c.Position, c.Id
                select new { mc.MemoryId, c.Id, Name = isArabic ? c.Arabic ?? c.Name : c.Name, c.Icon, c.Color, c.Hidden }
            ).ToListAsync(ct);
            var byMemory = categoryRows
                .GroupBy(x => x.MemoryId)
                .ToDictionary(g => g.Key, g => g.Select(x => new CategorySummary(x.Id, x.Name, x.Icon, x.Color, x.Hidden)).ToArray());
            var summaries = await Summaries(memoryIds, ct);
            rows = rows.Select(r => r with { Social = summaries[r.Id], Categories = byMemory.GetValueOrDefault(r.Id) ?? [] }).ToList();
        }
        return new(rows, filter.Offset, filter.Limit);
    }
}
