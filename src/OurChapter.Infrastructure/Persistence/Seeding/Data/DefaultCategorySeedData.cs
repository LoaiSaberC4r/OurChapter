using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OurChapter.Infrastructure.Persistence.Seeding.Data;

internal sealed record CategorySeedSpec(
    string SeedKey,
    Guid Id,
    string English,
    string Arabic,
    string Icon,
    string Color,
    string ArtworkFile);

internal static class DefaultCategorySeedData
{
    private const string ResourcePrefix = "OurChapter.Infrastructure.CategoryArtwork.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // Stable deterministic IDs ordered monotonically in SQL Server uniqueidentifier sort order (bytes 10..15)
    // so Couple Space creation (ORDER BY Id) provisions the 20 starter categories in natural order.
    public static readonly IReadOnlyList<CategorySeedSpec> Specs =
    [
        new("category:our-first-moments", Guid.Parse("a1c00000-0012-5000-8000-000000000001"), "Our First Moments", "بداياتنا", "heart", "#E76F81", "01-our-first-moments.png"),
        new("category:engagement", Guid.Parse("a1c00000-0012-5000-8000-000000000002"), "Engagement", "الخطوبة", "ring", "#C084FC", "02-engagement.png"),
        new("category:wedding", Guid.Parse("a1c00000-0012-5000-8000-000000000003"), "Wedding", "الفرح", "wedding", "#D4A373", "03-wedding.png"),
        new("category:honeymoon", Guid.Parse("a1c00000-0012-5000-8000-000000000004"), "Honeymoon", "شهر العسل", "island", "#14B8A6", "04-honeymoon.png"),
        new("category:birthdays", Guid.Parse("a1c00000-0012-5000-8000-000000000005"), "Birthdays", "أعياد الميلاد", "cake", "#F472B6", "05-birthdays.png"),
        new("category:anniversaries", Guid.Parse("a1c00000-0012-5000-8000-000000000006"), "Anniversaries", "ذكرياتنا السنوية", "calendar-heart", "#E11D48", "06-anniversaries.png"),
        new("category:travel", Guid.Parse("a1c00000-0012-5000-8000-000000000007"), "Travel", "السفر", "plane", "#3B82F6", "07-travel.png"),
        new("category:dates", Guid.Parse("a1c00000-0012-5000-8000-000000000008"), "Dates", "خروجاتنا", "coffee", "#F59E0B", "08-dates.png"),
        new("category:adventures", Guid.Parse("a1c00000-0012-5000-8000-000000000009"), "Adventures", "المغامرات", "mountain", "#16A34A", "09-adventures.png"),
        new("category:gifts", Guid.Parse("a1c00000-0012-5000-8000-00000000000a"), "Gifts", "الهدايا", "gift", "#DB2777", "10-gifts.png"),
        new("category:celebrations", Guid.Parse("a1c00000-0012-5000-8000-00000000000b"), "Celebrations", "الاحتفالات", "party", "#8B5CF6", "11-celebrations.png"),
        new("category:family", Guid.Parse("a1c00000-0012-5000-8000-00000000000c"), "Family", "العائلة", "family", "#F97316", "12-family.png"),
        new("category:friends", Guid.Parse("a1c00000-0012-5000-8000-00000000000d"), "Friends", "الأصدقاء", "users", "#06B6D4", "13-friends.png"),
        new("category:food-and-dining", Guid.Parse("a1c00000-0012-5000-8000-00000000000e"), "Food & Dining", "الأكل والمطاعم", "utensils", "#EF4444", "14-food-and-dining.png"),
        new("category:special-moments", Guid.Parse("a1c00000-0012-5000-8000-00000000000f"), "Special Moments", "لحظات مميزة", "sparkles", "#D946EF", "15-special-moments.png"),
        new("category:everyday-life", Guid.Parse("a1c00000-0012-5000-8000-000000000010"), "Everyday Life", "حياتنا اليومية", "sun", "#EAB308", "16-everyday-life.png"),
        new("category:achievements", Guid.Parse("a1c00000-0012-5000-8000-000000000011"), "Achievements", "الإنجازات", "trophy", "#CA8A04", "17-achievements.png"),
        new("category:our-home", Guid.Parse("a1c00000-0012-5000-8000-000000000012"), "Our Home", "بيتنا", "home", "#0D9488", "18-our-home.png"),
        new("category:funny-moments", Guid.Parse("a1c00000-0012-5000-8000-000000000013"), "Funny Moments", "لحظات مضحكة", "smile", "#84CC16", "19-funny-moments.png"),
        new("category:other-memories", Guid.Parse("a1c00000-0012-5000-8000-000000000014"), "Other Memories", "ذكريات أخرى", "camera", "#64748B", "20-other-memories.png")
    ];

    public static CatalogSeedEntry Materialize(CategorySeedSpec spec)
    {
        var artwork = LoadArtworkDataUri(spec.ArtworkFile);
        var style = new CategoryStyle(spec.Icon, spec.Color, null, artwork);
        var definition = JsonSerializer.Serialize(style, JsonOptions);
        return new CatalogSeedEntry(
            spec.SeedKey,
            spec.Id,
            "category",
            spec.English,
            spec.Arabic,
            definition);
    }

    public static string LoadArtworkDataUri(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = ResourcePrefix + fileName;
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded category artwork resource '{resourceName}' was not found in '{assembly.GetName().Name}'.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
    }
}
