using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Persistence.Seeding.Data;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed class FontSeeder(
    OurChapterDbContext db,
    TimeProvider clock,
    ILogger<FontSeeder> logger)
{
    public const string GroupName = "Fonts";

    public async Task<SeedGroupResult> SeedAsync(HashSet<string> trackedKeys, CancellationToken ct)
    {
        var items = FontSeedData.Entries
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

        logger.LogInformation(
            "Fonts created: {Created}, skipped: {Skipped}.",
            result.Created,
            result.Skipped);

        return result;
    }
}
