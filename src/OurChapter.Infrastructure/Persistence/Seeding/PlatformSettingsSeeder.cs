using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Persistence.Seeding.Data;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed class PlatformSettingsSeeder(
    OurChapterDbContext db,
    TimeProvider clock,
    ILogger<PlatformSettingsSeeder> logger)
{
    public const string GroupName = "PlatformSettings";

    public async Task<SeedGroupResult> SeedAsync(HashSet<string> trackedKeys, CancellationToken ct)
    {
        var items = PlatformSettingsSeedData.Entries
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
            "Platform settings created: {Created}, skipped: {Skipped}.",
            result.Created,
            result.Skipped);

        return result;
    }
}
