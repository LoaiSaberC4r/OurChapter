using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed class DatabaseSeeder(
    OurChapterDbContext db,
    InitialAdminSeeder adminSeeder,
    DefaultCategorySeeder defaultCategorySeeder,
    StudioCatalogSeeder studioCatalogSeeder,
    FontSeeder fontSeeder,
    SpaceThemeSeeder spaceThemeSeeder,
    PlatformSettingsSeeder platformSettingsSeeder,
    ILogger<DatabaseSeeder> logger)
{
    public async Task SeedAsync(DatabaseSeedingOptions seedingOptions, CancellationToken ct)
    {
        var enabledGroups = seedingOptions.EnabledGroups();
        var disabledGroups = seedingOptions.DisabledGroups();

        logger.LogInformation(
            "Automatic seeding enabled. Enabled groups: [{EnabledGroups}]. Disabled groups: [{DisabledGroups}].",
            string.Join(", ", enabledGroups),
            string.Join(", ", disabledGroups));

        if (!seedingOptions.AnyEnabled)
        {
            logger.LogInformation("Database seeding skipped because all individual seed groups are disabled.");
            return;
        }

        // Execute enabled seeders in deterministic dependency order.
        if (seedingOptions.Admin)
        {
            await adminSeeder.SeedAsync(ct);
        }

        var anyCatalogEnabled = seedingOptions.DefaultCategories ||
            seedingOptions.StudioCatalog ||
            seedingOptions.Fonts ||
            seedingOptions.SpaceThemes ||
            seedingOptions.PlatformSettings;

        if (anyCatalogEnabled)
        {
            // Single lightweight query loads all recorded seed keys so subsequent startups stay no-op.
            var trackedKeys = (await db.SeedRecords.AsNoTracking()
                .Where(x => x.Group != InitialAdminSeeder.GroupName)
                .Select(x => x.Key)
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

            if (seedingOptions.DefaultCategories)
            {
                await defaultCategorySeeder.SeedAsync(trackedKeys, ct);
            }

            if (seedingOptions.StudioCatalog)
            {
                await studioCatalogSeeder.SeedAsync(trackedKeys, ct);
            }

            if (seedingOptions.Fonts)
            {
                await fontSeeder.SeedAsync(trackedKeys, ct);
            }

            if (seedingOptions.SpaceThemes)
            {
                await spaceThemeSeeder.SeedAsync(trackedKeys, ct);
            }

            if (seedingOptions.PlatformSettings)
            {
                await platformSettingsSeeder.SeedAsync(trackedKeys, ct);
            }
        }

        logger.LogInformation("Database seeding completed successfully.");
    }
}
