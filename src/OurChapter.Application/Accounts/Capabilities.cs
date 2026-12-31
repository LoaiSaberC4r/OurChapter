using System.Text.Json;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;

namespace OurChapter.Application.Accounts;

public sealed record CurrentUserPermissions(bool IsAdmin, string[] Permissions)
{
    public static CurrentUserPermissions FromClaims(IEnumerable<string?> claims)
    {
        var granted = claims
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToHashSet(StringComparer.Ordinal);
        var permissions = AdminPermissions.All
            .Where(granted.Contains)
            .ToArray();
        return new(permissions.Length > 0, permissions);
    }
}

public sealed record CurrentUserFeatures(bool Generation, bool Import, bool Bulk)
{
    public bool IsEnabled(string feature) => feature switch
    {
        FeatureAvailability.Generation => Generation,
        FeatureAvailability.Import => Import,
        FeatureAvailability.Bulk => Bulk,
        _ => true
    };
}

public sealed class FeatureAvailability(IStore db) : ISlice
{
    public const string Generation = "generation";
    public const string Import = "import";
    public const string Bulk = "bulk";

    public static bool IsControlledOperation(string kind) =>
        kind is Generation or Import or Bulk;

    public static CurrentUserFeatures Evaluate(IEnumerable<string?> publishedDefinitions)
    {
        bool generation = true, import = true, bulk = true;
        foreach (var json in publishedDefinitions)
        {
            if (string.IsNullOrWhiteSpace(json)) continue;
            try
            {
                var flag = JsonSerializer.Deserialize<FeatureSwitch>(json, JsonSerializerOptions.Web);
                if (flag?.Enabled != false) continue;
                switch (flag.Key)
                {
                    case Generation: generation = false; break;
                    case Import: import = false; break;
                    case Bulk: bulk = false; break;
                }
            }
            catch (JsonException) { /* Older catalog labels have no executable meaning. */ }
        }
        return new(generation, import, bulk);
    }

    public async Task<CurrentUserFeatures> GetEffective(CancellationToken ct)
    {
        var definitions = await db.Catalog
            .AsNoTracking()
            .Where(x => x.Kind == "setting" && x.Published && x.Definition != null)
            .Select(x => x.Definition!)
            .ToListAsync(ct);
        return Evaluate(definitions);
    }
}
