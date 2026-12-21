namespace OurChapter.Application.Library;

public sealed record CategoryInput(string Name, Guid? Image, int Position, bool Hidden = false, int Version = 0);
public sealed record CategoryView(Guid Id, string Name, Guid? Image, int Position, bool Hidden, int Version);
public sealed class Categories(Actor actor, IStore db) : ISlice
{
    public Task<List<CategoryView>> List(CancellationToken ct) => db.Categories.Where(x => x.SpaceId == actor.Space)
        .OrderBy(x => x.Position).ThenBy(x => x.Id).Select(x => new CategoryView(x.Id, actor.Language == "ar" ? x.Arabic ?? x.Name : x.Name, x.Image, x.Position, x.Hidden, x.Version)).ToListAsync(ct);
    public async Task<Receipt> Save(Guid? id, CategoryInput data, CancellationToken ct)
    {
        if (data.Image is Guid image) await Assets.RequireReady(db, actor.Space, [image], "photo", ct);
        Category item;
        if (id == null) { item = Category.Create(actor.Space, data.Name, null, data.Image, data.Position); db.Categories.Add(item); }
        else
        {
            item = Found(await db.Categories.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == id, ct));
            item.Edit(data.Version, data.Name, data.Image, data.Position, data.Hidden);
        }
        await db.SaveChangesAsync(ct);
        return new(item.Id, item.Version);
    }
}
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
    DateOnly? From = null, DateOnly? Until = null, int Offset = 0, int Limit = 30, string View = "gallery") : IQuery;
public sealed record MemoryCard(Guid Id, string Title, DateOnly Date, Guid Primary, string? Location, int Version);
public sealed record MemoryView(Guid Id, int Version, MemoryContent Content);

public sealed class Memories(IStore db, Actor actor) : IHandler<SaveMemory, Receipt>, IHandler<Explore, Page<MemoryCard>>
{
    public IQueryable<Memory> Visible() => db.Memories.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    public async Task<Receipt> Handle(SaveMemory request, CancellationToken ct)
    {
        var data = request.Content;
        data.Validate();
        await Assets.RequireReady(db, actor.Space, data.Photos, "photo", ct);
        await Assets.RequireReady(db, actor.Space, data.Extras ?? [], null, ct);
        Require(await db.Categories.CountAsync(x => x.SpaceId == actor.Space && data.Categories.Contains(x.Id), ct) == data.Categories.Length, "categories.invalid");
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
        return new(item.Id, item.Version);
    }
    public async Task<MemoryView> Get(Guid id, CancellationToken ct)
    {
        var x = Found(await Visible().AsNoTracking().Include(x => x.Categories).Include(x => x.Photos).SingleOrDefaultAsync(x => x.Id == id, ct));
        return new(x.Id, x.Version, new(x.Title, x.Date, x.Photos.Select(p => p.AssetId).ToArray(), x.Categories.Select(c => c.CategoryId).ToArray(), x.Primary, x.Description, x.Location, x.Tags, x.Extras, x.Links));
    }
    public async Task<Page<MemoryCard>> Handle(Explore filter, CancellationToken ct)
    {
        Require(filter.Offset >= 0 && filter.Limit is >= 1 and <= 100 && filter.View is "gallery" or "timeline" or "category" or "book");
        var q = Visible();
        if (filter.Search != null) q = q.Where(x => x.Title.Contains(filter.Search) || x.Description != null && x.Description.Contains(filter.Search));
        if (filter.Location != null) q = q.Where(x => x.Location == filter.Location);
        if (filter.Tag != null) q = q.Where(x => x.Tags.Contains(filter.Tag));
        if (filter.Category != null) q = q.Where(x => x.Categories.Any(c => c.CategoryId == filter.Category));
        if (filter.From != null) q = q.Where(x => x.Date >= filter.From);
        if (filter.Until != null) q = q.Where(x => x.Date <= filter.Until);
        var rows = await (filter.View == "book" ? q.OrderBy(x => x.Date) : q.OrderByDescending(x => x.Date)).ThenBy(x => x.Id)
            .Skip(filter.Offset).Take(filter.Limit).Select(x => new MemoryCard(x.Id, x.Title, x.Date, x.Primary, x.Location, x.Version)).ToListAsync(ct);
        return new(rows, filter.Offset, filter.Limit);
    }
}
