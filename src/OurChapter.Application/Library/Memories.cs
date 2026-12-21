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
    DateOnly? From = null, DateOnly? Until = null, int Offset = 0, int Limit = 30, string View = "gallery", Guid? Creator = null, string? Sort = null, bool Favorites = false) : IQuery;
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
