namespace OurChapter.Infrastructure.Persistence.Seeding;

internal sealed record SeedGroupResult(
    string Group,
    int Created,
    int Skipped,
    IReadOnlyDictionary<string, int>? CreatedByKind = null,
    IReadOnlyDictionary<string, int>? SkippedByKind = null);

internal sealed record AdminSeedResult(
    bool Created,
    int PermissionsAssigned,
    Guid? AdminAccountId);
