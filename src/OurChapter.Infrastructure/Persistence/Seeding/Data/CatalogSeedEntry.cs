namespace OurChapter.Infrastructure.Persistence.Seeding.Data;

internal sealed record CatalogSeedEntry(
    string SeedKey,
    Guid Id,
    string Kind,
    string English,
    string Arabic,
    string? Definition,
    string[]? AlternateNames = null,
    string? SettingKey = null);
