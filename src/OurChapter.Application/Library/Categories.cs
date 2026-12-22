namespace OurChapter.Application.Library;

public sealed record CategoryInput(string Name, Guid? Image, int Position, bool Hidden = false, int Version = 0,
    string? Icon = null, string? Color = null, string? Description = null);
public sealed record CategoryView(Guid Id, string Name, Guid? Image, int Position, bool Hidden, int Version,
    string? Icon, string? Color, string? Description, bool IsDefault, string Representative);
public sealed class Categories(Actor actor, IStore db, IAtomic atomic) : ISlice
{
    private const string Fallback = "/api/v1/categories/default-image";
    public async Task<List<CategoryView>> List(CancellationToken ct)
    {
        var list = await db.Categories.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null)
            .OrderBy(x => x.Position).ThenBy(x => x.Id).ToListAsync(ct);
        var images = list.Select(x => x.Image).OfType<Guid>().ToArray();
        var ready = await db.Assets.Where(x => x.SpaceId == actor.Space && x.Scope == "shared" && x.Deleted == null &&
            x.State == "ready" && images.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        return list.Select(x => new CategoryView(x.Id, actor.Language == "ar" ? x.Arabic ?? x.Name : x.Name, x.Image.HasValue && ready.Contains(x.Image.Value) ? x.Image : null, x.Position,
            x.Hidden, x.Version, x.Icon, x.Color, x.Description, x.DefaultName != null, x.Image is Guid id && ready.Contains(id) ?
            $"/api/v1/media/{id}?preview=true" : CategoryStyle.Parse(x.DefaultStyle).Artwork ?? Fallback)).ToList();
    }
    private async Task<Category> Find(Guid id, CancellationToken ct) => Found(await db.Categories.SingleOrDefaultAsync(x =>
        x.SpaceId == actor.Space && x.Id == id && x.Deleted == null, ct));
    public Task<Receipt> Reset(Guid id, int version, CancellationToken ct) => atomic.Run(async () =>
    {
        var item = await Find(id, ct);
        item.Reset(version);
        return new Receipt(item.Id, item.Version);
    }, ct);
    public Task<Receipt> Save(Guid? id, CategoryInput data, CancellationToken ct) => atomic.Run(async () =>
    {
        if (data.Image is Guid image) await Assets.RequireReady(db, actor.Space, [image], "photo", ct);
        var style = new CategoryStyle(data.Icon, data.Color, data.Description);
        Category item;
        if (id == null)
        {
            item = Category.Create(actor.Space, data.Name, null, data.Image, data.Position, data.Hidden, style);
            db.Categories.Add(item);
        }
        else
        {
            item = await Find(id.Value, ct);
            item.Edit(data.Version, data.Name, data.Image, data.Position, data.Hidden, style);
        }
        return new Receipt(item.Id, item.Version);
    }, ct);
}
