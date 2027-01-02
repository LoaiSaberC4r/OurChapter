using System.Text.Json;
using Microsoft.Extensions.Logging;
using OurChapter.Application.Books;
using OurChapter.Infrastructure.Media;
using OurChapter.Infrastructure.Persistence.Seeding.Data;

namespace OurChapter.Infrastructure.Persistence.Seeding;

internal static class CatalogSeedSupport
{
    private sealed record ExistingCatalogRow(
        Guid Id,
        string Kind,
        string English,
        string Arabic,
        string? Definition);

    public static CatalogItem ValidateAndBuild(CatalogSeedEntry entry)
    {
        try
        {
            Require((entry.Definition?.Length ?? 0) <= 65536 && entry.English.Length <= 120 && entry.Arabic.Length <= 120,
                "catalog.definition");
            Layouts.ValidateCatalog(entry.Kind, entry.Definition);
            if (entry.Kind == "category")
            {
                var style = CategoryStyle.Parse(entry.Definition);
                Require(!string.IsNullOrWhiteSpace(style.Artwork), "category.style");
                CatalogArtwork.Verify(style.Artwork!);
            }

            return CatalogItem.Create(entry.Kind, entry.English, entry.Arabic, entry.Definition, entry.Id);
        }
        catch (Exception ex) when (ex is Rule or JsonException or FormatException or InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"Catalog seed item '{entry.SeedKey}' (kind '{entry.Kind}', id '{entry.Id}') failed validation: {ex.Message}",
                ex);
        }
    }

    public static async Task<SeedGroupResult> SeedGroupAsync(
        OurChapterDbContext db,
        TimeProvider clock,
        ILogger logger,
        string groupName,
        IReadOnlyList<(string SeedKey, string Kind, Func<CatalogSeedEntry> Materialize)> items,
        HashSet<string> alreadyTrackedKeys,
        CancellationToken ct)
    {
        var createdByKind = new Dictionary<string, int>(StringComparer.Ordinal);
        var skippedByKind = new Dictionary<string, int>(StringComparer.Ordinal);

        // Fast no-op path: when every seed key in this group is already recorded in system.DatabaseSeeds,
        // avoid loading catalog rows, decoding embedded artwork, or opening a write transaction.
        var pendingCandidates = new List<(string SeedKey, string Kind, Func<CatalogSeedEntry> Materialize)>(items.Count);
        foreach (var item in items)
        {
            if (alreadyTrackedKeys.Contains(item.SeedKey))
            {
                Increment(skippedByKind, item.Kind);
            }
            else
            {
                pendingCandidates.Add(item);
            }
        }

        if (pendingCandidates.Count == 0)
        {
            return new SeedGroupResult(groupName, 0, items.Count, createdByKind, skippedByKind);
        }

        var strategy = db.Database.CreateExecutionStrategy();
        var committed = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var groupCreatedByKind = new Dictionary<string, int>(StringComparer.Ordinal);
            var groupSkippedByKind = new Dictionary<string, int>(skippedByKind, StringComparer.Ordinal);
            var keysToRecord = new List<string>(pendingCandidates.Count);

            var pendingKeyArray = pendingCandidates.Select(x => x.SeedKey).ToArray();
            var trackedNow = (await db.SeedRecords.AsNoTracking()
                .Where(x => pendingKeyArray.Contains(x.Key))
                .Select(x => x.Key)
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

            var unresolved = new List<(string SeedKey, string Kind, Func<CatalogSeedEntry> Materialize)>(pendingCandidates.Count);
            foreach (var candidate in pendingCandidates)
            {
                if (trackedNow.Contains(candidate.SeedKey))
                {
                    Increment(groupSkippedByKind, candidate.Kind);
                    keysToRecord.Add(candidate.SeedKey);
                }
                else
                {
                    unresolved.Add(candidate);
                }
            }

            if (unresolved.Count == 0)
            {
                await tx.CommitAsync(ct);
                return (Created: 0, CreatedByKind: groupCreatedByKind, SkippedByKind: groupSkippedByKind, RecordedKeys: keysToRecord);
            }

            var kinds = unresolved.Select(x => x.Kind).Distinct(StringComparer.Ordinal).ToArray();

            // Load only lightweight columns for reconciliation; avoid loading large category artwork blobs or template JSON.
            var existingRows = await db.Catalog.AsNoTracking()
                .Where(x => kinds.Contains(x.Kind))
                .Select(x => new ExistingCatalogRow(
                    x.Id,
                    x.Kind,
                    x.English,
                    x.Arabic,
                    x.Kind == "setting" || x.Kind == "font" ? x.Definition : null))
                .ToListAsync(ct);

            var now = clock.GetUtcNow();
            var createdItems = new List<CatalogItem>();
            var newSeedRecords = new List<SeedRecord>();

            foreach (var candidate in unresolved)
            {
                ct.ThrowIfCancellationRequested();
                var entry = candidate.Materialize();
                var matched = FindExistingMatch(existingRows, entry, logger);

                if (matched is not null)
                {
                    Increment(groupSkippedByKind, entry.Kind);
                    newSeedRecords.Add(new SeedRecord
                    {
                        Key = entry.SeedKey,
                        Group = groupName,
                        TargetId = matched.Id,
                        Metadata = entry.Kind,
                        AppliedAtUtc = now
                    });
                    keysToRecord.Add(entry.SeedKey);
                    continue;
                }

                var validated = ValidateAndBuild(entry);
                createdItems.Add(validated);
                existingRows.Add(new ExistingCatalogRow(
                    validated.Id,
                    validated.Kind,
                    validated.English,
                    validated.Arabic,
                    validated.Kind is "setting" or "font" ? validated.Definition : null));

                newSeedRecords.Add(new SeedRecord
                {
                    Key = entry.SeedKey,
                    Group = groupName,
                    TargetId = validated.Id,
                    Metadata = entry.Kind,
                    AppliedAtUtc = now
                });
                keysToRecord.Add(entry.SeedKey);
                Increment(groupCreatedByKind, entry.Kind);
            }

            if (createdItems.Count > 0)
            {
                db.Catalog.AddRange(createdItems);
                db.Audits.Add(new Audit
                {
                    UserId = Guid.Empty,
                    ResourceType = "catalog",
                    Fields = $"{groupName}:created={createdItems.Count}",
                    Action = "admin.bootstrap.catalog",
                    At = now
                });
            }

            if (newSeedRecords.Count > 0)
            {
                db.SeedRecords.AddRange(newSeedRecords);
            }

            if (createdItems.Count > 0 || newSeedRecords.Count > 0)
            {
                await db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
            return (Created: createdItems.Count, CreatedByKind: groupCreatedByKind, SkippedByKind: groupSkippedByKind, RecordedKeys: keysToRecord);
        });

        foreach (var key in committed.RecordedKeys)
        {
            alreadyTrackedKeys.Add(key);
        }

        var totalSkipped = committed.SkippedByKind.Values.Sum();
        return new SeedGroupResult(
            groupName,
            committed.Created,
            totalSkipped,
            committed.CreatedByKind,
            committed.SkippedByKind);
    }

    public static async Task RefreshUntouchedSeededGroupAsync(
        OurChapterDbContext db,
        TimeProvider clock,
        string groupName,
        string refreshRevision,
        IReadOnlyList<(string SeedKey, string Kind, Func<CatalogSeedEntry> Materialize)> items,
        HashSet<string> alreadyTrackedKeys,
        CancellationToken ct)
    {
        var refreshKey = $"{refreshRevision}:{groupName}";
        if (alreadyTrackedKeys.Contains(refreshKey)) return;

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            if (await db.SeedRecords.AsNoTracking().AnyAsync(x => x.Key == refreshKey, ct))
            {
                await tx.CommitAsync(ct);
                return;
            }

            var materialized = items.Select(x => x.Materialize()).ToArray();
            var targetIds = materialized.Select(x => x.Id).ToArray();
            var rows = await db.Catalog
                .Where(x => targetIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, ct);

            var now = clock.GetUtcNow();
            var updatedCount = 0;
            foreach (var entry in materialized)
            {
                ct.ThrowIfCancellationRequested();
                if (rows.TryGetValue(entry.Id, out var row) && row.Version == 1 && row.Published &&
                    !string.Equals(row.Definition, entry.Definition, StringComparison.Ordinal))
                {
                    _ = ValidateAndBuild(entry);
                    row.RefreshSeedDefinition(entry.Definition);
                    updatedCount++;
                }
            }

            db.SeedRecords.Add(new SeedRecord
            {
                Key = refreshKey,
                Group = groupName,
                TargetId = null,
                Metadata = $"refreshed={updatedCount}",
                AppliedAtUtc = now
            });
            if (updatedCount > 0)
            {
                db.Audits.Add(new Audit
                {
                    UserId = Guid.Empty,
                    ResourceType = "catalog",
                    Fields = $"{groupName}:{refreshRevision}:refreshed={updatedCount}",
                    Action = "admin.bootstrap.catalog",
                    At = now
                });
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });

        alreadyTrackedKeys.Add(refreshKey);
    }

    private static ExistingCatalogRow? FindExistingMatch(
        List<ExistingCatalogRow> existingRows,
        CatalogSeedEntry entry,
        ILogger logger)
    {
        // 1. Exact stable seed identifier match (e.g. scripts/studio-catalog.sql or prior run).
        var byId = existingRows.FirstOrDefault(x => x.Id == entry.Id);
        if (byId is not null)
        {
            return byId;
        }

        // 2. Kind-specific logical uniqueness matching.
        List<ExistingCatalogRow> logicalMatches;

        if (entry.Kind == "setting" && !string.IsNullOrWhiteSpace(entry.SettingKey))
        {
            logicalMatches = existingRows
                .Where(x => x.Kind == "setting" && string.Equals(ExtractSettingKey(x.Definition), entry.SettingKey, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Id)
                .ToList();
        }
        else if (entry.Kind == "font" && !string.IsNullOrWhiteSpace(entry.Definition))
        {
            var expectedKeys = BuildNormalizedNameSet(entry);
            logicalMatches = existingRows
                .Where(x => x.Kind == "font" && (
                    string.Equals(x.Definition?.Trim(), entry.Definition.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    MatchesNormalizedName(x, expectedKeys)))
                .OrderBy(x => x.Id)
                .ToList();
        }
        else
        {
            var expectedKeys = BuildNormalizedNameSet(entry);
            logicalMatches = existingRows
                .Where(x => x.Kind == entry.Kind && MatchesNormalizedName(x, expectedKeys))
                .OrderBy(x => x.Id)
                .ToList();
        }

        if (logicalMatches.Count == 0)
        {
            return null;
        }

        if (logicalMatches.Count > 1)
        {
            logger.LogWarning(
                "Ambiguous existing catalog matches ({MatchCount}) found for seed item {SeedKey} (kind {Kind}). Preserving existing records without overwriting or inserting duplicates.",
                logicalMatches.Count,
                entry.SeedKey,
                entry.Kind);
        }

        return logicalMatches[0];
    }

    private static HashSet<string> BuildNormalizedNameSet(CatalogSeedEntry entry)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal)
        {
            SearchText.Key(entry.English),
            SearchText.Key(entry.Arabic)
        };
        if (entry.AlternateNames is not null)
        {
            foreach (var alias in entry.AlternateNames)
            {
                if (!string.IsNullOrWhiteSpace(alias))
                {
                    keys.Add(SearchText.Key(alias));
                }
            }
        }
        return keys;
    }

    private static bool MatchesNormalizedName(ExistingCatalogRow row, HashSet<string> expectedKeys)
    {
        if (!string.IsNullOrWhiteSpace(row.English) && expectedKeys.Contains(SearchText.Key(row.English)))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(row.Arabic) && expectedKeys.Contains(SearchText.Key(row.Arabic)))
        {
            return true;
        }

        return false;
    }

    private static string? ExtractSettingKey(string? definition)
    {
        if (string.IsNullOrWhiteSpace(definition))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<FeatureSwitch>(definition, JsonSerializerOptions.Web)?.Key;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Increment(Dictionary<string, int> counts, string kind)
    {
        counts[kind] = counts.TryGetValue(kind, out var existing) ? existing + 1 : 1;
    }
}
