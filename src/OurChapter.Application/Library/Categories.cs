namespace OurChapter.Application.Library;

public sealed record CategoryInput(string Name, Guid? Image, int Position, bool Hidden = false, int Version = 0,
    string? Icon = null, string? Color = null, string? Description = null);
public sealed record CategoryView(Guid Id, string Name, Guid? Image, int Position, bool Hidden, int Version,
    string? Icon, string? Color, string? Description, bool IsDefault, string Representative, int MemoryCount = 0);
public sealed record CategoryOrderItem(Guid Id, int Version);
public sealed record CategoryReorderInput(CategoryOrderItem[] Items);
public sealed record CategoryImpact(Guid Id, int AffectedMemories, int ExclusiveMemories, bool ReplacementRequired);
public sealed class Categories(Actor actor, IStore db, IAtomic atomic) : ISlice
{
    private const string Fallback = "/api/v1/categories/default-image";
    // The global catalogue can contain overlapping translations. Provision one
    // deterministic default per name, using the same keys as edits and resets.
    internal static IEnumerable<Category> Defaults(Guid space, IEnumerable<CatalogItem> published)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var position = 0;
        foreach (var item in published)
        {
            var english = SearchText.Key(item.English);
            var arabic = SearchText.Key(item.Arabic);
            if (used.Contains(english) || used.Contains(arabic)) continue;
            used.Add(english);
            used.Add(arabic);
            yield return Category.Copy(space, item, position++);
        }
    }
    public async Task<List<CategoryView>> List(CancellationToken ct)
    {
        if (!await db.Categories.AsNoTracking().AnyAsync(x => x.SpaceId == actor.Space, ct))
        {
            var defaults = await db.Catalog.AsNoTracking().Where(x => x.Kind == "category" && x.Published)
                .OrderBy(x => x.Id).ToListAsync(ct);
            if (defaults.Count > 0)
            {
                await atomic.Run(async () =>
                {
                    if (!await db.Categories.AnyAsync(x => x.SpaceId == actor.Space, ct))
                        db.Categories.AddRange(Defaults(actor.Space, defaults));
                    return true;
                }, ct);
            }
        }
        var list = await db.Categories.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null)
            .OrderBy(x => x.Position).ThenBy(x => x.Id).ToListAsync(ct);
        var images = list.Select(x => x.Image).OfType<Guid>().ToArray();
        var ready = images.Length == 0
            ? []
            : await db.Assets.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Scope == "shared" && x.Deleted == null &&
                x.State == "ready" && images.Contains(x.Id)).Select(x => x.Id).ToHashSetAsync(ct);
        var counts = await db.Memories.AsNoTracking()
            .Where(m => m.SpaceId == actor.Space && m.Deleted == null)
            .SelectMany(m => m.Categories)
            .GroupBy(c => c.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return list.Select(x => new CategoryView(x.Id, actor.Language == "ar" ? x.Arabic ?? x.Name : x.Name,
            x.Image.HasValue && ready.Contains(x.Image.Value) ? x.Image : null, x.Position,
            x.Hidden, x.Version, x.Icon, x.Color, x.Description, x.DefaultName != null,
            x.Image is Guid id && ready.Contains(id) ? $"/api/v1/media/{id}?preview=true" : CategoryStyle.Parse(x.DefaultStyle).Artwork ?? Fallback,
            counts.GetValueOrDefault(x.Id))).ToList();
    }
    private async Task<Category> Find(Guid id, CancellationToken ct) => Found(await db.Categories.SingleOrDefaultAsync(x =>
        x.SpaceId == actor.Space && x.Id == id && x.Deleted == null, ct));
    internal async Task EnsureUniqueName(Guid? excludeId, string? english, string? arabic, CancellationToken ct)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(english)) keys.Add(SearchText.Key(english));
        if (!string.IsNullOrWhiteSpace(arabic)) keys.Add(SearchText.Key(arabic));
        if (keys.Count == 0) return;
        var existing = await db.Categories.AsNoTracking()
            .Where(x => x.SpaceId == actor.Space && x.Deleted == null && (excludeId == null || x.Id != excludeId.Value))
            .Select(x => new { x.Name, x.Arabic })
            .ToListAsync(ct);
        var conflict = existing.Any(x =>
            keys.Contains(SearchText.Key(x.Name)) ||
            (!string.IsNullOrWhiteSpace(x.Arabic) && keys.Contains(SearchText.Key(x.Arabic))));
        Require(!conflict, "category.duplicate", 409);
    }
    public async Task<CategoryImpact> Impact(Guid id, CancellationToken ct)
    {
        var category = await Find(id, ct);
        var linked = await db.Memories.AsNoTracking()
            .Where(m => m.SpaceId == actor.Space && m.Categories.Any(c => c.CategoryId == category.Id))
            .Select(m => new { Deleted = m.Deleted != null, Count = m.Categories.Count })
            .ToListAsync(ct);
        return new(
            category.Id,
            linked.Count(x => !x.Deleted),
            linked.Count(x => !x.Deleted && x.Count == 1),
            linked.Any(x => x.Count == 1));
    }
    public Task<Receipt> Reset(Guid id, int version, CancellationToken ct) => atomic.Run(async () =>
    {
        var item = await Find(id, ct);
        await EnsureUniqueName(item.Id, item.DefaultName, item.DefaultArabic, ct);
        item.Reset(version);
        return new Receipt(item.Id, item.Version);
    }, ct);
    public async Task<List<CategoryView>> Reorder(CategoryReorderInput input, CancellationToken ct)
    {
        Require(input?.Items is { Length: > 0 and <= 500 }, "categories.invalid");
        Require(input!.Items.All(x => x != null && x.Id != Guid.Empty && x.Version > 0) &&
            input.Items.Select(x => x.Id).Distinct().Count() == input.Items.Length, "categories.invalid");
        await atomic.Run(async () =>
        {
            var existing = await db.Categories.Where(x => x.SpaceId == actor.Space && x.Deleted == null)
                .ToDictionaryAsync(x => x.Id, ct);
            Require(existing.Count == input.Items.Length && input.Items.All(x => existing.ContainsKey(x.Id)), "conflict", 409);
            for (var i = 0; i < input.Items.Length; i++)
            {
                var entry = input.Items[i];
                existing[entry.Id].Reorder(entry.Version, i);
            }
            return true;
        }, ct);
        return await List(ct);
    }
    public Task<Receipt> Save(Guid? id, CategoryInput data, CancellationToken ct) => atomic.Run(async () =>
    {
        var trimmed = Text(data.Name, 120);
        await EnsureUniqueName(id, trimmed, null, ct);
        if (data.Image is Guid image) await Assets.RequireReady(db, actor.Space, [image], "photo", ct);
        var style = new CategoryStyle(data.Icon, data.Color, data.Description);
        Category item;
        if (id == null)
        {
            item = Category.Create(actor.Space, trimmed, null, data.Image, data.Position, data.Hidden, style);
            db.Categories.Add(item);
        }
        else
        {
            item = await Find(id.Value, ct);
            item.Edit(data.Version, trimmed, data.Image, data.Position, data.Hidden, style);
        }
        return new Receipt(item.Id, item.Version);
    }, ct);
}
