namespace OurChapter.Application.Library;

public sealed record SaveMemory(Guid? Id, int Version, MemoryContent Content) : ICommand;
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
public sealed record MemoryCard(Guid Id, string Title, DateOnly Date, Guid Primary, string? Location, int Version);
public sealed record MemoryView(Guid Id, int Version, MemoryContent Content, Guid? Creator = null, Guid? LastEditor = null, DateTimeOffset? Created = null, DateTimeOffset? Updated = null);

public sealed class Memories(IStore db, Actor actor, TimeProvider clock) : IHandler<SaveMemory, Receipt>, IHandler<Explore, Page<MemoryCard>>
{
    public IQueryable<Memory> Visible() => db.Memories.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    public async Task<Receipt> Handle(SaveMemory request, CancellationToken ct)
    {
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
        return new(item.Id, item.Version);
    }
    public async Task<MemoryView> Get(Guid id, CancellationToken ct)
    {
        var x = Found(await Visible().AsNoTracking().Include(x => x.Categories).Include(x => x.Photos).SingleOrDefaultAsync(x => x.Id == id, ct));
        return new(x.Id, x.Version, new(x.Title, x.Date, x.Photos.OrderBy(p => p.Position).ThenBy(p => p.AssetId).Select(p => p.AssetId).ToArray(), x.Categories.Select(c => c.CategoryId).ToArray(), x.Primary, x.Description, x.Location, x.Tags, x.Extras, x.Links), x.Creator, x.LastEditor, x.Created, x.Updated);
    }
    public async Task<Page<MemoryCard>> Handle(Explore filter, CancellationToken ct)
    {
        Require(filter.Offset >= 0 && filter.Limit is >= 1 and <= 100 && filter.View is "gallery" or "timeline" or "category" or "book");
        var q = Visible();
        if (filter.Search != null) q = q.Where(x => x.Title.Contains(filter.Search) || x.Description != null && x.Description.Contains(filter.Search));
        if (filter.Location != null) q = q.Where(x => x.Location == filter.Location);
        if (filter.Tag != null) q = q.Where(x => x.Tags.Contains(filter.Tag));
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
                a.Deleted == null && a.Kind == filter.MediaType && x.Extras.Contains(a.Id)));
        if (filter.Book.HasValue)
        {
            var json = Found(await db.Books.Where(b => b.Id == filter.Book && b.SpaceId == actor.Space && b.Deleted == null)
                .Select(b => b.Snapshot).SingleOrDefaultAsync(ct));
            var sources = Design.Parse(json).Pages.Select(p => p.SourceMemory).OfType<Guid>().Distinct().ToArray();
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
            .Skip(filter.Offset).Take(filter.Limit).Select(x => new MemoryCard(x.Id, x.Title, x.Date, x.Primary, x.Location, x.Version)).ToListAsync(ct);
        return new(rows, filter.Offset, filter.Limit);
    }
}
