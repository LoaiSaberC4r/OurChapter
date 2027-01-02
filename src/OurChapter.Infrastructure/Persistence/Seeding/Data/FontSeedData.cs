namespace OurChapter.Infrastructure.Persistence.Seeding.Data;

internal static class FontSeedData
{
    public static readonly IReadOnlyList<CatalogSeedEntry> Entries =
    [
        // 3 Classic Generic Fallbacks (preserved stable IDs)
        new("font:sans-serif", Guid.Parse("a1f00000-0012-5000-8000-000000000001"), "font", "Sans Serif", "خط بسيط", "sans-serif"),
        new("font:serif", Guid.Parse("a1f00000-0012-5000-8000-000000000002"), "font", "Serif", "خط كلاسيكي", "serif"),
        new("font:monospace", Guid.Parse("a1f00000-0012-5000-8000-000000000003"), "font", "Monospace", "خط ثابت العرض", "monospace"),

        // 9 Curated Arabic & Bilingual Typefaces
        new("font:aref-ruqaa", Guid.Parse("a1f00000-0012-5000-8000-000000000004"), "font", "Aref Ruqaa", "خط الرقعة", "aref-ruqaa"),
        new("font:el-messiri", Guid.Parse("a1f00000-0012-5000-8000-000000000005"), "font", "El Messiri", "خط المسيري", "el-messiri"),
        new("font:amiri", Guid.Parse("a1f00000-0012-5000-8000-000000000006"), "font", "Amiri", "خط أميري", "amiri"),
        new("font:tajawal", Guid.Parse("a1f00000-0012-5000-8000-000000000007"), "font", "Tajawal", "خط تجوال", "tajawal"),
        new("font:cairo", Guid.Parse("a1f00000-0012-5000-8000-000000000008"), "font", "Cairo", "خط كايرو", "cairo"),
        new("font:reem-kufi", Guid.Parse("a1f00000-0012-5000-8000-000000000009"), "font", "Reem Kufi", "خط ريم كوفي", "reem-kufi"),
        new("font:marhey", Guid.Parse("a1f00000-0012-5000-8000-00000000000a"), "font", "Marhey", "خط مرحي", "marhey"),
        new("font:noto-naskh", Guid.Parse("a1f00000-0012-5000-8000-00000000000b"), "font", "Noto Naskh Arabic", "خط النسخ العربي", "noto-naskh"),
        new("font:noto-sans-arabic", Guid.Parse("a1f00000-0012-5000-8000-00000000000c"), "font", "Noto Sans Arabic", "خط نوتو الحديث", "noto-sans-arabic"),

        // 6 Curated Latin Editorial & Handwritten Typefaces
        new("font:lora", Guid.Parse("a1f00000-0012-5000-8000-00000000000d"), "font", "Lora Editorial", "لورا التحريري", "lora"),
        new("font:inter", Guid.Parse("a1f00000-0012-5000-8000-00000000000e"), "font", "Inter Clean", "إنتر العصري", "inter"),
        new("font:caveat", Guid.Parse("a1f00000-0012-5000-8000-00000000000f"), "font", "Caveat Handwritten", "كافيت اليدوي", "caveat"),
        new("font:playfair-display", Guid.Parse("a1f00000-0012-5000-8000-000000000010"), "font", "Playfair Display", "بلاي فير الفاخر", "playfair-display"),
        new("font:dancing-script", Guid.Parse("a1f00000-0012-5000-8000-000000000011"), "font", "Dancing Script", "دانسنج سكريبت", "dancing-script"),
        new("font:jetbrains-mono", Guid.Parse("a1f00000-0012-5000-8000-000000000012"), "font", "JetBrains Mono", "جيت برينز الرقمي", "jetbrains-mono")
    ];
}
