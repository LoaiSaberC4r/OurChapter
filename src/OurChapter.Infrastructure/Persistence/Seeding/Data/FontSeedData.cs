namespace OurChapter.Infrastructure.Persistence.Seeding.Data;

internal static class FontSeedData
{
    public static readonly IReadOnlyList<CatalogSeedEntry> Entries =
    [
        new("font:sans-serif", Guid.Parse("a1f00000-0012-5000-8000-000000000001"), "font", "Sans Serif", "خط بسيط", "sans-serif"),
        new("font:serif", Guid.Parse("a1f00000-0012-5000-8000-000000000002"), "font", "Serif", "خط كلاسيكي", "serif"),
        new("font:monospace", Guid.Parse("a1f00000-0012-5000-8000-000000000003"), "font", "Monospace", "خط ثابت العرض", "monospace")
    ];
}
