namespace OurChapter.Infrastructure.Persistence.Seeding.Data;

internal static class SpaceThemeSeedData
{
    public static readonly IReadOnlyList<CatalogSeedEntry> Entries =
    [
        new("space-theme:classic", Guid.Parse("a1500000-0012-5000-8000-000000000001"), "space-theme", "Classic", "كلاسيكي",
            """{"background":"#151034","text":"#F8F7FF","accent":"#FDE68A","font":"tajawal","headingFont":"el-messiri","pattern":"starfield"}"""),
        new("space-theme:romantic", Guid.Parse("a1500000-0012-5000-8000-000000000002"), "space-theme", "Romantic", "رومانسي",
            """{"background":"#2A1238","text":"#FFF1F2","accent":"#F472B6","font":"tajawal","headingFont":"amiri","pattern":"parchment-glow"}"""),
        new("space-theme:ocean", Guid.Parse("a1500000-0012-5000-8000-000000000003"), "space-theme", "Ocean", "المحيط",
            """{"background":"#0E1E3B","text":"#E0F2FE","accent":"#38BDF8","font":"cairo","headingFont":"el-messiri","pattern":"starfield"}"""),
        new("space-theme:forest", Guid.Parse("a1500000-0012-5000-8000-000000000004"), "space-theme", "Forest", "الطبيعة",
            """{"background":"#0F2429","text":"#ECFDF5","accent":"#34D399","font":"tajawal","headingFont":"amiri","pattern":"linen"}"""),
        new("space-theme:lavender", Guid.Parse("a1500000-0012-5000-8000-000000000005"), "space-theme", "Lavender", "لافندر",
            """{"background":"#221445","text":"#F5F3FF","accent":"#C084FC","font":"cairo","headingFont":"el-messiri","pattern":"starfield"}"""),
        new("space-theme:midnight", Guid.Parse("a1500000-0012-5000-8000-000000000006"), "space-theme", "Midnight", "منتصف الليل",
            """{"background":"#0C091E","text":"#F8F7FF","accent":"#A5B4FC","font":"tajawal","headingFont":"el-messiri","pattern":"starfield"}""")
    ];
}
