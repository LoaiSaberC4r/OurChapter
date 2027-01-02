using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Persistence.Seeding.Data;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed class DefaultCategorySeeder(
    OurChapterDbContext db,
    TimeProvider clock,
    ILogger<DefaultCategorySeeder> logger)
{
    public const string GroupName = "DefaultCategories";

    public async Task<SeedGroupResult> SeedAsync(HashSet<string> trackedKeys, CancellationToken ct)
    {
        EnsureDistinctStarterCategoryNames();

        var items = DefaultCategorySeedData.Specs
            .Select(spec => (spec.SeedKey, Kind: "category", Materialize: (Func<CatalogSeedEntry>)(() => DefaultCategorySeedData.Materialize(spec))))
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
            "Default categories created: {Created}, skipped: {Skipped}.",
            result.Created,
            result.Skipped);

        var hasPublishedCategory = await db.Catalog.AsNoTracking()
            .AnyAsync(x => x.Kind == "category" && x.Published, ct);
        if (!hasPublishedCategory)
        {
            logger.LogWarning(
                "No published default categories are currently available in administration.Catalog. Existing administrator choices were preserved, but new Couple Space creation (POST /api/v1/space) will return 503 catalog.unavailable until an administrator publishes at least one category.");
        }

        return result;
    }

    private static void EnsureDistinctStarterCategoryNames()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spec in DefaultCategorySeedData.Specs)
        {
            var englishKey = SearchText.Key(spec.English);
            var arabicKey = SearchText.Key(spec.Arabic);
            if (!used.Add(englishKey) || !used.Add(arabicKey))
            {
                throw new InvalidOperationException(
                    $"Default category seed definition '{spec.SeedKey}' has a duplicate or overlapping normalized name.");
            }
        }
    }
}
