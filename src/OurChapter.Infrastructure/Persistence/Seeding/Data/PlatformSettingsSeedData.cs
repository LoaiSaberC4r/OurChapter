namespace OurChapter.Infrastructure.Persistence.Seeding.Data;

// Current Operations.Start treats absent feature switches as enabled (enabled != false).
// Initial records preserve that active default while making them explicitly manageable.
internal static class PlatformSettingsSeedData
{
    public static readonly IReadOnlyList<CatalogSeedEntry> Entries =
    [
        new("setting:generation", Guid.Parse("a1e00000-0012-5000-8000-000000000001"), "setting", "Book Generation", "إنشاء الكتب", """{"key":"generation","enabled":true}""", SettingKey: "generation"),
        new("setting:import", Guid.Parse("a1e00000-0012-5000-8000-000000000002"), "setting", "Data Import", "استيراد البيانات", """{"key":"import","enabled":true}""", SettingKey: "import"),
        new("setting:bulk", Guid.Parse("a1e00000-0012-5000-8000-000000000003"), "setting", "Bulk Operations", "العمليات المجمعة", """{"key":"bulk","enabled":true}""", SettingKey: "bulk")
    ];
}
