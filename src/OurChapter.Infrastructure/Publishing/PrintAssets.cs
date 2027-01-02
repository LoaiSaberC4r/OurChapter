using System.Net;
using System.Reflection;
using System.Text;
using OurChapter.Infrastructure.Media;
using static System.FormattableString;

namespace OurChapter.Infrastructure.Publishing;

internal static class PrintAssets
{
    private const string FontResourcePrefix = "OurChapter.Infrastructure.PrintFonts.";

    private static readonly IReadOnlyDictionary<string, (string Family, string[] Resources)> BuiltInFontMap =
        new Dictionary<string, (string, string[])>(StringComparer.Ordinal)
        {
            ["sans-serif"] = ("oc-sans", ["tajawal-ar.woff2", "inter-lat.woff2"]),
            ["serif"] = ("oc-serif", ["amiri-ar.woff2", "lora-lat.woff2"]),
            ["monospace"] = ("oc-mono", ["jetbrains-mono-lat.woff2"]),
            ["aref-ruqaa"] = ("oc-aref-ruqaa", ["aref-ruqaa-ar.woff2", "aref-ruqaa-lat.woff2"]),
            ["el-messiri"] = ("oc-el-messiri", ["el-messiri-ar.woff2", "el-messiri-lat.woff2"]),
            ["amiri"] = ("oc-amiri", ["amiri-ar.woff2", "amiri-lat.woff2"]),
            ["tajawal"] = ("oc-tajawal", ["tajawal-ar.woff2", "tajawal-lat.woff2"]),
            ["cairo"] = ("oc-cairo", ["cairo-ar.woff2", "cairo-lat.woff2"]),
            ["reem-kufi"] = ("oc-reem-kufi", ["reem-kufi-ar.woff2", "reem-kufi-lat.woff2"]),
            ["marhey"] = ("oc-marhey", ["marhey-ar.woff2", "marhey-lat.woff2"]),
            ["noto-naskh"] = ("oc-noto-naskh", ["noto-naskh-ar.woff2", "noto-naskh-lat.woff2"]),
            ["noto-sans-arabic"] = ("oc-noto-sans-arabic", ["noto-sans-arabic-ar.woff2", "noto-sans-arabic-lat.woff2"]),
            ["lora"] = ("oc-lora", ["lora-lat.woff2", "amiri-ar.woff2"]),
            ["inter"] = ("oc-inter", ["inter-lat.woff2", "tajawal-ar.woff2"]),
            ["caveat"] = ("oc-caveat", ["caveat-lat.woff2", "aref-ruqaa-ar.woff2"]),
            ["playfair-display"] = ("oc-playfair", ["playfair-display-lat.woff2", "amiri-ar.woff2"]),
            ["dancing-script"] = ("oc-dancing", ["dancing-script-lat.woff2", "aref-ruqaa-ar.woff2"]),
            ["jetbrains-mono"] = ("oc-jetbrains", ["jetbrains-mono-lat.woff2"])
        };

    public static string CssFontFamily(string? font, IReadOnlyDictionary<Guid, string> customFamilyMap)
    {
        if (string.IsNullOrWhiteSpace(font)) return "'oc-sans', sans-serif";
        if (Canvas.CustomFontAssetId(font) is Guid id && customFamilyMap.TryGetValue(id, out var customName))
            return $"'{customName}', 'oc-sans', sans-serif";
        if (BuiltInFontMap.TryGetValue(font, out var entry))
            return $"'{entry.Family}', 'oc-sans', sans-serif";
        return "'oc-sans', sans-serif";
    }

    public static async Task<(string FontCss, Dictionary<Guid, string> CustomFamilies)> BuildFontFacesAsync(
        Canvas[] pages,
        OurChapterDbContext db,
        IPrivateVolume files,
        CancellationToken ct)
    {
        var usedBuiltIns = new HashSet<string>(StringComparer.Ordinal) { "sans-serif" };
        var usedCustomIds = new HashSet<Guid>();
        foreach (var page in pages)
        {
            foreach (var element in page.Elements)
            {
                if (string.IsNullOrWhiteSpace(element.Font)) continue;
                if (Canvas.CustomFontAssetId(element.Font) is Guid cid) usedCustomIds.Add(cid);
                else if (BuiltInFontMap.ContainsKey(element.Font)) usedBuiltIns.Add(element.Font);
            }
        }

        var css = new StringBuilder();
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var key in usedBuiltIns)
        {
            if (!BuiltInFontMap.TryGetValue(key, out var def)) continue;
            foreach (var resFile in def.Resources)
            {
                using var stream = assembly.GetManifestResourceStream(FontResourcePrefix + resFile);
                if (stream == null) continue;
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct);
                var b64 = Convert.ToBase64String(ms.ToArray());
                css.Append("@font-face{font-family:'").Append(def.Family)
                   .Append("';src:url('data:font/woff2;base64,").Append(b64)
                   .Append("') format('woff2');font-display:block;}");
            }
        }

        var customFamilies = new Dictionary<Guid, string>();
        if (usedCustomIds.Count > 0)
        {
            var rows = await db.CatalogAssets.AsNoTracking()
                .Where(x => x.Kind == "font" && usedCustomIds.Contains(x.Id))
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                var filePath = files.FilePath(row.Id, "catalog");
                if (!File.Exists(filePath)) continue;
                var bytes = await File.ReadAllBytesAsync(filePath, ct);
                var format = row.Mime switch
                {
                    "font/woff2" => "woff2",
                    "font/woff" => "woff",
                    "font/otf" => "opentype",
                    _ => "truetype"
                };
                var family = $"oc-custom-{row.Id:N}";
                customFamilies[row.Id] = family;
                css.Append("@font-face{font-family:'").Append(family)
                   .Append("';src:url('data:").Append(row.Mime).Append(";base64,")
                   .Append(Convert.ToBase64String(bytes))
                   .Append("') format('").Append(format).Append("');font-display:block;}");
            }
        }

        return (css.ToString(), customFamilies);
    }

    public static string PageBackgroundStyle(string? raw)
    {
        var bg = Canvas.TryParseBackground(raw);
        if (bg == null) return "background:#ffffff";
        if (bg.Type == "solid") return $"background:{bg.Color ?? "#ffffff"}";
        if (bg.Type == "gradient")
        {
            var from = bg.From ?? "#120d2c";
            var to = bg.To ?? "#2a1b54";
            if (bg.Direction == "radial")
                return $"background:radial-gradient(circle at 50% 35%, {from} 0%, {to} 100%)";
            var angle = bg.Angle ?? 145;
            return Invariant($"background:linear-gradient({angle}deg, {from} 0%, {to} 100%)");
        }
        var baseColor = bg.Color ?? "#fffcf5";
        var ink = bg.Ink ?? "#4338ca";
        return bg.Pattern switch
        {
            "lined-journal" => $"background-color:{baseColor};background-image:repeating-linear-gradient(to bottom, transparent 0, transparent 9mm, {ink}28 9mm, {ink}28 9.3mm)",
            "dot-grid" => $"background-color:{baseColor};background-image:radial-gradient({ink}38 0.45mm, transparent 0.45mm);background-size:6mm 6mm",
            "linen" => $"background-color:{baseColor};background-image:repeating-linear-gradient(45deg, {ink}10 0, {ink}10 1mm, transparent 1mm, transparent 4mm), repeating-linear-gradient(-45deg, {ink}0c 0, {ink}0c 1mm, transparent 1mm, transparent 4mm)",
            "starfield" => $"background-color:{baseColor};background-image:radial-gradient(circle at 20% 25%, {ink}88 0.6mm, transparent 0.7mm), radial-gradient(circle at 78% 18%, {ink}aa 0.8mm, transparent 0.9mm), radial-gradient(circle at 62% 74%, {ink}77 0.5mm, transparent 0.6mm), radial-gradient(circle at 18% 82%, {ink}66 0.6mm, transparent 0.7mm), radial-gradient(circle at 86% 64%, {ink}88 0.5mm, transparent 0.6mm), radial-gradient(circle at 50% 42%, {ink}22 0%, transparent 65%)",
            "parchment-glow" => $"background-color:{baseColor};background-image:radial-gradient(circle at 50% 50%, transparent 55%, {ink}22 100%)",
            _ => $"background:{baseColor}"
        };
    }

    public static void AppendArtwork(StringBuilder html, Element element, string? customAssetKey)
    {
        if (customAssetKey != null)
        {
            html.Append("<img style='width:100%;height:100%;object-fit:contain' data-asset='")
                .Append(customAssetKey).Append("'>");
            return;
        }
        var primitive = element.Primitive();
        var svgInner = primitive switch
        {
            "rectangle" => "<path fill='currentColor' d='M0 0H100V100H0Z'/>",
            "ellipse" => "<path fill='currentColor' d='M0 50a50 50 0 1 0 100 0a50 50 0 1 0 -100 0'/>",
            "triangle" => "<path fill='currentColor' d='M50 0L100 100H0Z'/>",
            "diamond" => "<path fill='currentColor' d='M50 0L100 50L50 100L0 50Z'/>",
            "star" => "<path fill='currentColor' d='M50 0L62 35L100 36L70 59L81 96L50 74L19 96L30 59L0 36L38 35Z'/>",
            "heart" => "<path fill='currentColor' d='M50 96C42 84 4 56 4 30C4 12 18 2 33 2C42 2 48 8 50 15C52 8 58 2 67 2C82 2 96 12 96 30C96 56 58 84 50 96Z'/>",
            "flourish" => "<path fill='currentColor' d='M0 50Q32 0 50 50Q68 100 100 50Q68 74 50 50Q32 26 0 50Z'/>",
            "frame" => "<path fill='currentColor' fill-rule='evenodd' d='M0 0H100V100H0ZM4 4H96V96H4Z'/>",
            "oval-frame" => "<path fill='currentColor' fill-rule='evenodd' d='M0 50a50 50 0 1 0 100 0a50 50 0 1 0 -100 0M4 50a46 46 0 1 0 92 0a46 46 0 1 0 -92 0'/>",
            "polaroid" => "<path fill='currentColor' fill-rule='evenodd' d='M2 2H98V98H2ZM9 9H91V76H9Z'/><line x1='24' y1='87' x2='76' y2='87' stroke='currentColor' stroke-opacity='.35' stroke-width='2' stroke-linecap='round'/>",
            "double-gold" => "<rect x='3' y='3' width='94' height='94' fill='none' stroke='currentColor' stroke-width='2.6'/><rect x='9' y='9' width='82' height='82' fill='none' stroke='currentColor' stroke-width='1.3' stroke-opacity='.75'/><circle cx='9' cy='9' r='2.5' fill='currentColor'/><circle cx='91' cy='9' r='2.5' fill='currentColor'/><circle cx='9' cy='91' r='2.5' fill='currentColor'/><circle cx='91' cy='91' r='2.5' fill='currentColor'/>",
            "photo-corners" => "<path fill='currentColor' d='M2 2H26L2 26ZM98 2H74L98 26ZM2 98H26L2 74ZM98 98H74L98 74Z'/>",
            "arch" => "<path fill='none' stroke='currentColor' stroke-width='3.5' d='M8 96V48A42 42 0 0 1 92 48V96Z'/><path fill='none' stroke='currentColor' stroke-width='1.2' stroke-opacity='.6' d='M14 91V48A36 36 0 0 1 86 48V91Z'/>",
            "postage-stamp" => "<rect x='6' y='6' width='88' height='88' fill='none' stroke='currentColor' stroke-width='3' stroke-dasharray='5 4'/><rect x='13' y='13' width='74' height='74' fill='none' stroke='currentColor' stroke-width='1.2' stroke-opacity='.65'/>",
            "filmstrip" => "<rect x='3' y='6' width='94' height='88' fill='none' stroke='currentColor' stroke-width='3'/><rect x='15' y='12' width='70' height='76' fill='none' stroke='currentColor' stroke-width='1.5'/><g fill='currentColor'><rect x='6' y='14' width='6' height='9' rx='1'/><rect x='6' y='30' width='6' height='9' rx='1'/><rect x='6' y='46' width='6' height='9' rx='1'/><rect x='6' y='62' width='6' height='9' rx='1'/><rect x='6' y='78' width='6' height='9' rx='1'/><rect x='88' y='14' width='6' height='9' rx='1'/><rect x='88' y='30' width='6' height='9' rx='1'/><rect x='88' y='46' width='6' height='9' rx='1'/><rect x='88' y='62' width='6' height='9' rx='1'/><rect x='88' y='78' width='6' height='9' rx='1'/></g>",
            "ornate-corner" => "<rect x='6' y='6' width='88' height='88' rx='8' fill='none' stroke='currentColor' stroke-width='2.2'/><path fill='none' stroke='currentColor' stroke-width='2.4' d='M6 26C16 26 26 16 26 6M94 26C84 26 74 16 74 6M6 74C16 74 26 84 26 94M94 74C84 74 74 84 74 94'/>",
            "rings" => "<circle cx='38' cy='58' r='24' fill='none' stroke='currentColor' stroke-width='5'/><circle cx='64' cy='58' r='24' fill='none' stroke='currentColor' stroke-width='4.5' stroke-opacity='.82'/><polygon points='51,14 60,24 51,34 42,24' fill='currentColor'/>",
            "wax-letter" => "<rect x='10' y='24' width='80' height='54' rx='6' fill='none' stroke='currentColor' stroke-width='3.5'/><polyline points='12,26 50,54 88,26' fill='none' stroke='currentColor' stroke-width='3'/><circle cx='50' cy='54' r='9' fill='currentColor'/>",
            "wax-seal" => "<circle cx='50' cy='50' r='38' fill='currentColor' fill-opacity='.18' stroke='currentColor' stroke-width='4' stroke-dasharray='12 4'/><circle cx='50' cy='50' r='26' fill='none' stroke='currentColor' stroke-width='2'/><path fill='currentColor' d='M50 64C46 58 34 49 34 41C34 35 38 32 43 32C46 32 49 34 50 37C51 34 54 32 57 32C62 32 66 35 66 41C66 49 54 58 50 64Z'/>",
            "washi-tape" => "<polygon points='4,28 96,28 92,38 96,48 92,58 96,68 4,68 8,58 4,48 8,38' fill='currentColor' fill-opacity='.34' stroke='currentColor' stroke-width='2'/><line x1='14' y1='48' x2='86' y2='48' stroke='currentColor' stroke-opacity='.45' stroke-width='2' stroke-dasharray='6 5'/>",
            "camera" => "<rect x='10' y='30' width='80' height='52' rx='10' fill='none' stroke='currentColor' stroke-width='4'/><path fill='none' stroke='currentColor' stroke-width='3.5' d='M32 30L38 18H62L68 30'/><circle cx='50' cy='56' r='15' fill='none' stroke='currentColor' stroke-width='4'/><circle cx='76' cy='42' r='3.5' fill='currentColor'/>",
            "compass" => "<circle cx='50' cy='50' r='40' fill='none' stroke='currentColor' stroke-width='3.5'/><polygon points='50,16 58,50 50,84 42,50' fill='currentColor' fill-opacity='.3' stroke='currentColor' stroke-width='2'/><polygon points='50,16 58,50 42,50' fill='currentColor'/><circle cx='50' cy='50' r='4' fill='#ffffff'/>",
            "crescent-stars" => "<path fill='currentColor' d='M56 16A34 34 0 1 0 82 74A27 27 0 1 1 56 16Z'/><path fill='currentColor' d='M76 24l3 7 7 3-7 3-3 7-3-7-7-3 7-3zM64 46l2 5 5 2-5 2-2 5-2-5-5-2 5-2z'/>",
            "hand-heart" => "<path fill='none' stroke='currentColor' stroke-width='4.5' stroke-linecap='round' stroke-linejoin='round' d='M50 86C36 72 14 55 14 34C14 19 25 12 36 12C43 12 48 17 50 23C52 17 57 12 64 12C75 12 86 19 86 34C86 55 64 72 50 86Z'/><path fill='none' stroke='currentColor' stroke-width='2' stroke-opacity='.55' d='M50 76C39 65 22 51 22 35C22 25 29 20 36 20'/>",
            "rose" => "<circle cx='50' cy='38' r='20' fill='currentColor' fill-opacity='.22' stroke='currentColor' stroke-width='3'/><path fill='none' stroke='currentColor' stroke-width='3' stroke-linecap='round' d='M50 38c6-6 12 0 8 8-6 8-18 6-20-4-2-12 10-20 22-16M50 58V92M50 74C38 72 34 66 32 62M50 78C62 76 66 70 68 66'/>",
            "butterfly" => "<path fill='currentColor' fill-opacity='.3' stroke='currentColor' stroke-width='3' d='M50 48C38 22 10 18 12 42C14 56 32 58 50 52C34 58 20 72 28 84C36 92 46 78 50 62C54 78 64 92 72 84C80 72 66 58 50 52C68 58 86 56 88 42C90 18 62 22 50 48Z'/><line x1='50' y1='32' x2='50' y2='76' stroke='currentColor' stroke-width='3.5' stroke-linecap='round'/>",
            "paper-plane" => "<polygon points='92,14 8,48 42,58 52,90 64,66 84,74' fill='currentColor' fill-opacity='.25' stroke='currentColor' stroke-width='3.5' stroke-linejoin='round'/><line x1='92' y1='14' x2='42' y2='58' stroke='currentColor' stroke-width='3'/>",
            "coffee" => "<path fill='none' stroke='currentColor' stroke-width='4' d='M20 42H70V68A20 20 0 0 1 50 88H40A20 20 0 0 1 20 68Z'/><path fill='none' stroke='currentColor' stroke-width='4' d='M70 48H79A9 9 0 0 1 79 66H70'/><path fill='none' stroke='currentColor' stroke-width='3' stroke-linecap='round' d='M34 32C30 24 38 18 34 12M52 32C48 24 56 18 52 12'/>",
            "chapter-divider" => "<line x1='6' y1='50' x2='38' y2='50' stroke='currentColor' stroke-width='2.5' stroke-linecap='round'/><line x1='62' y1='50' x2='94' y2='50' stroke='currentColor' stroke-width='2.5' stroke-linecap='round'/><polygon points='50,36 60,50 50,64 40,50' fill='currentColor'/><circle cx='22' cy='50' r='3' fill='currentColor'/><circle cx='78' cy='50' r='3' fill='currentColor'/>",
            "botanical-wreath" => "<path fill='none' stroke='currentColor' stroke-width='2.6' d='M36 86A38 38 0 1 1 64 86'/><g fill='currentColor' fill-opacity='.8'><ellipse cx='16' cy='50' rx='6' ry='3' transform='rotate(-30 16 50)'/><ellipse cx='84' cy='50' rx='6' ry='3' transform='rotate(30 84 50)'/><ellipse cx='24' cy='26' rx='6' ry='3' transform='rotate(20 24 26)'/><ellipse cx='76' cy='26' rx='6' ry='3' transform='rotate(-20 76 26)'/><ellipse cx='24' cy='72' rx='6' ry='3' transform='rotate(-55 24 72)'/><ellipse cx='76' cy='72' rx='6' ry='3' transform='rotate(55 76 72)'/></g>",
            "constellation-arc" => "<path fill='none' stroke='currentColor' stroke-width='2' stroke-dasharray='4 4' d='M10 74Q50 18 90 74'/><circle cx='14' cy='68' r='4' fill='currentColor'/><circle cx='34' cy='42' r='3.5' fill='currentColor'/><path fill='currentColor' d='M50 22l3 8 8 3-8 3-3 8-3-8-8-3 8-3z'/><circle cx='66' cy='42' r='3.5' fill='currentColor'/><circle cx='86' cy='68' r='4' fill='currentColor'/>",
            "filigree-corner" => "<path fill='none' stroke='currentColor' stroke-width='3.5' stroke-linecap='round' d='M10 90V16A6 6 0 0 1 16 10H90'/><path fill='none' stroke='currentColor' stroke-width='2.2' d='M10 48C26 48 48 26 48 10M24 24C34 24 44 34 44 44'/><circle cx='22' cy='22' r='4' fill='currentColor'/>",
            "sparkle-cluster" => "<path fill='currentColor' d='M48 12l7 24 24 7-24 7-7 24-7-24-24-7 24-7zM78 58l4 12 12 4-12 4-4 12-4-12-12-4 12-4zM22 68l3 8 8 3-8 3-3 8-3-8-8-3 8-3z'/>",
            "wave-flourish" => "<path fill='none' stroke='currentColor' stroke-width='3.5' stroke-linecap='round' d='M6 56C20 30 34 30 50 50C66 70 80 70 94 44'/><path fill='none' stroke='currentColor' stroke-width='1.8' stroke-opacity='.6' stroke-linecap='round' d='M14 66C28 44 40 44 50 56C60 68 72 68 86 52'/>",
            "olive-branch" => "<path fill='none' stroke='currentColor' stroke-width='3' stroke-linecap='round' d='M14 82Q50 48 86 20'/><g fill='currentColor'><ellipse cx='32' cy='62' rx='8' ry='4' transform='rotate(-45 32 62)'/><ellipse cx='48' cy='58' rx='8' ry='4' transform='rotate(20 48 58)'/><ellipse cx='54' cy='42' rx='8' ry='4' transform='rotate(-45 54 42)'/><ellipse cx='68' cy='40' rx='8' ry='4' transform='rotate(20 68 40)'/><ellipse cx='74' cy='26' rx='8' ry='4' transform='rotate(-40 74 26)'/></g>",
            "crown" => "<polygon points='12,76 18,34 38,54 50,24 62,54 82,34 88,76' fill='currentColor' fill-opacity='.25' stroke='currentColor' stroke-width='3.5' stroke-linejoin='round'/><line x1='12' y1='84' x2='88' y2='84' stroke='currentColor' stroke-width='4' stroke-linecap='round'/><circle cx='50' cy='20' r='4' fill='currentColor'/>",
            _ => null
        };
        if (svgInner != null)
        {
            var preserve = element.Kind == "frame" ? "none" : "xMidYMid meet";
            html.Append("<svg viewBox='0 0 100 100' preserveAspectRatio='").Append(preserve)
                .Append("' style='position:absolute;inset:0;width:100%;height:100%'>")
                .Append(svgInner).Append("</svg>");
        }
        var literal = element.Text ?? (primitive == null ? element.Icon : null);
        if (!string.IsNullOrEmpty(literal))
            html.Append("<span style='position:relative'>").Append(WebUtility.HtmlEncode(literal)).Append("</span>");
    }
}
