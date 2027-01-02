using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Persistence.Seeding.Data;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed class StudioCatalogSeeder(
    OurChapterDbContext db,
    TimeProvider clock,
    ILogger<StudioCatalogSeeder> logger)
{
    public const string GroupName = "StudioCatalog";

    public async Task<SeedGroupResult> SeedAsync(HashSet<string> trackedKeys, CancellationToken ct)
    {
        var items = StudioCatalogSeedData.Entries
            .Select(entry => (entry.SeedKey, entry.Kind, Materialize: (Func<CatalogSeedEntry>)(() => entry)))
            .ToArray();

        var result = await CatalogSeedSupport.SeedGroupAsync(
            db,
            clock,
            logger,
            GroupName,
            items,
            trackedKeys,
            ct);

        await CatalogSeedSupport.RefreshUntouchedSeededGroupAsync(
            db,
            clock,
            GroupName,
            "refresh:v2",
            items,
            trackedKeys,
            ct);

        if (result.Created > 0 && result.CreatedByKind is not null)
        {
            logger.LogInformation(
                "Studio catalog created: {Created}, skipped: {Skipped} (book themes: {Themes}, book templates: {Templates}, frames: {Frames}, decorations: {Decorations}, stickers: {Stickers}, backgrounds: {Backgrounds}).",
                result.Created,
                result.Skipped,
                Count(result.CreatedByKind, "theme"),
                Count(result.CreatedByKind, "template"),
                Count(result.CreatedByKind, "frame"),
                Count(result.CreatedByKind, "decoration"),
                Count(result.CreatedByKind, "sticker"),
                Count(result.CreatedByKind, "background"));
        }
        else
        {
            logger.LogInformation(
                "Studio catalog created: {Created}, skipped: {Skipped}.",
                result.Created,
                result.Skipped);
        }

        return result;
    }

    private static int Count(IReadOnlyDictionary<string, int> map, string kind) =>
        map.TryGetValue(kind, out var value) ? value : 0;
}
