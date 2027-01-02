using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Persistence.Seeding.Data;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed class SpaceThemeSeeder(
    OurChapterDbContext db,
    TimeProvider clock,
    ILogger<SpaceThemeSeeder> logger)
{
    public const string GroupName = "SpaceThemes";

    public async Task<SeedGroupResult> SeedAsync(HashSet<string> trackedKeys, CancellationToken ct)
    {
        var items = SpaceThemeSeedData.Entries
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

        logger.LogInformation(
            "Space themes created: {Created}, skipped: {Skipped}.",
            result.Created,
            result.Skipped);

        return result;
    }
}
