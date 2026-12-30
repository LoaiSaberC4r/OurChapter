namespace OurChapter.Infrastructure.Persistence.Seeding.Data;

internal static class SpaceThemeSeedData
{
    public static readonly IReadOnlyList<CatalogSeedEntry> Entries =
    [
        new("space-theme:classic", Guid.Parse("a1500000-0012-5000-8000-000000000001"), "space-theme", "Classic", "كلاسيكي", """{"background":"#FFFFFF","text":"#1F2937","font":"sans-serif"}"""),
        new("space-theme:romantic", Guid.Parse("a1500000-0012-5000-8000-000000000002"), "space-theme", "Romantic", "رومانسي", """{"background":"#FFF1F2","text":"#881337","font":"serif"}"""),
        new("space-theme:ocean", Guid.Parse("a1500000-0012-5000-8000-000000000003"), "space-theme", "Ocean", "المحيط", """{"background":"#EFF6FF","text":"#1E3A8A","font":"sans-serif"}"""),
        new("space-theme:forest", Guid.Parse("a1500000-0012-5000-8000-000000000004"), "space-theme", "Forest", "الطبيعة", """{"background":"#F0FDF4","text":"#14532D","font":"sans-serif"}"""),
        new("space-theme:lavender", Guid.Parse("a1500000-0012-5000-8000-000000000005"), "space-theme", "Lavender", "لافندر", """{"background":"#FAF5FF","text":"#581C87","font":"serif"}"""),
        new("space-theme:midnight", Guid.Parse("a1500000-0012-5000-8000-000000000006"), "space-theme", "Midnight", "منتصف الليل", """{"background":"#111827","text":"#F9FAFB","font":"sans-serif"}""")
    ];
}
