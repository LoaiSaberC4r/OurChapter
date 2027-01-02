using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace OurChapter.Domain;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PageBackground(
    string Type,
    string? Color = null,
    string? From = null,
    string? To = null,
    string? Direction = null,
    int? Angle = null,
    string? Pattern = null,
    string? Ink = null)
{
    public static readonly IReadOnlySet<string> SupportedPatterns = new HashSet<string>(StringComparer.Ordinal)
    {
        "lined-journal", "dot-grid", "linen", "starfield", "parchment-glow"
    };

    public void Validate()
    {
        Rule.Require(Type is "solid" or "gradient" or "pattern", "canvas.color");
        if (Type == "solid")
        {
            Rule.Require(Color != null, "canvas.color");
            Canvas.CheckColor(Color);
            return;
        }
        if (Type == "gradient")
        {
            Rule.Require(From != null && To != null, "canvas.color");
            Canvas.CheckColor(From);
            Canvas.CheckColor(To);
            Rule.Require(Direction is null or "linear" or "radial", "canvas.color");
            Rule.Require(Angle is null or (>= 0 and <= 360), "canvas.color");
            return;
        }
        Rule.Require(Color != null && Pattern != null && SupportedPatterns.Contains(Pattern), "canvas.color");
        Canvas.CheckColor(Color);
        Canvas.CheckColor(Ink);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Appearance(double Opacity = 1, double Radius = 0, bool Shadow = false, bool FlipX = false, bool FlipY = false,
    string Fit = "contain", double PanX = .5, double PanY = .5, double Zoom = 1, bool Locked = false, bool Hidden = false,
    Guid? Group = null, string Direction = "auto", double LineHeight = 1.5, double Spacing = 0, double Seconds = 1)
{
    public void Validate()
    {
        Rule.Require(Opacity is >= 0 and <= 1 && Radius is >= 0 and <= 5000 && Fit is "contain" or "cover" &&
            PanX is >= 0 and <= 1 && PanY is >= 0 and <= 1 && Zoom is >= 1 and <= 4 && Group != Guid.Empty &&
            Direction is "auto" or "ltr" or "rtl" && LineHeight is >= .8 and <= 4 && Spacing is >= -4 and <= 50 &&
            Seconds is >= .5 and <= 2, "canvas.bounds");
    }
}
public sealed record Attachment(Guid Id, string Kind);
public sealed record Chapter(Guid Id, string Title);
public sealed record PageDetails(Guid? ChapterId = null, Guid? Spread = null, string? CoverSide = null, double Volume = 1, bool Loop = false);
public sealed record Binding(string Direction, Chapter[] Chapters, double Volume = 1, bool Loop = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Element(Guid Id, string Kind, double X, double Y, double Width, double Height, int Layer,
    double Rotation = 0, string? Text = null, Guid? Media = null, string? Color = null, string? Font = null, double FontSize = 18,
    string Alignment = "start", string? Link = null, string? Animation = null, string? Icon = null, bool Loop = false, bool Autoplay = false,
    string? SourceField = null, Guid? Qr = null, bool Print = true, bool Bold = false, bool Italic = false,
    bool ContinueAcrossPages = false, string? PrintFallback = null, double Volume = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Appearance? Style = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Attachment[]? Attachments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Panorama = false)
{
    public static readonly IReadOnlySet<string> FramePrimitives = new HashSet<string>(StringComparer.Ordinal)
    {
        "rectangle", "ellipse", "round", "frame", "oval-frame",
        "polaroid", "double-gold", "photo-corners", "arch", "postage-stamp", "filmstrip", "ornate-corner"
    };

    public static readonly IReadOnlySet<string> ArtworkPrimitives = new HashSet<string>(StringComparer.Ordinal)
    {
        "rectangle", "ellipse", "triangle", "diamond", "star", "heart", "flourish",
        "rings", "wax-letter", "wax-seal", "washi-tape", "camera", "compass",
        "crescent-stars", "hand-heart", "rose", "butterfly", "paper-plane", "coffee",
        "chapter-divider", "botanical-wreath", "constellation-arc", "filigree-corner",
        "sparkle-cluster", "wave-flourish", "olive-branch", "crown"
    };

    public Guid? CustomAssetId() =>
        Icon != null && Icon.StartsWith("asset:", StringComparison.Ordinal) &&
        Guid.TryParseExact(Icon[6..], "D", out var id) && id != Guid.Empty
            ? id
            : null;

    // Stores a validated named vector primitive, an authenticated catalog PNG reference
    // ("asset:<guid>"), or literal glyphs in Icon. Never interpret as markup or external URL.
    public string? Primitive()
    {
        if (CustomAssetId().HasValue) return null;
        return Kind switch
        {
            "frame" => Icon switch
            {
                "ellipse" or "round" or "oval-frame" => "oval-frame",
                "polaroid" or "double-gold" or "photo-corners" or "arch" or "postage-stamp" or "filmstrip" or "ornate-corner" => Icon,
                _ => "frame"
            },
            "shape" or "sticker" or "decoration" => Icon switch
            {
                not null when ArtworkPrimitives.Contains(Icon) => Icon,
                null or "" when Kind == "shape" => "rectangle",
                null or "" when Text == null => Kind == "sticker" ? "star" : "flourish",
                _ => null
            },
            _ => null
        };
    }

    public void Validate()
    {
        Rule.Require(Id != Guid.Empty && Kind is "text" or "photo" or "video" or "audio" or "frame" or "sticker" or "decoration" or "note" or "shape" or "date" or "qr" or "placeholder");
        Rule.Require((Kind == "qr") == Qr.HasValue && (!Qr.HasValue || Qr != Guid.Empty && Width == Height && Rotation == 0 && Link == null), "qr.invalid");
        Rule.Require((PrintFallback?.Length ?? 0) <= 500 && SourceField is null or "title" or "date" or "description" or "primary");
        Rule.Require(X is >= -10000 and <= 10000 && Y is >= -10000 and <= 10000 && Width is > 0 and <= 10000 && Height is > 0 and <= 10000 &&
            Rotation is >= -360 and <= 360 && FontSize is >= 4 and <= 512 && Alignment is "start" or "center" or "end", "canvas.bounds");
        Rule.Require(Kind is not ("photo" or "video" or "audio") ? Media == null : Media.HasValue);
        Rule.Require(Canvas.ValidFont(Font) && (Text?.Length ?? 0) <= 20000 && (Icon?.Length ?? 0) <= 128);
        Rule.Require(Volume is >= 0 and <= 1, "playback.volume");
        Rule.Require(Animation is null or "fade" or "slide" or "zoom" or "pulse");
        Rule.Require(Link == null || Uri.TryCreate(Link, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo == "");
        Style?.Validate();
        Rule.Require(Media != Guid.Empty && (Attachments == null || Kind == "note" && Attachments.Length <= 12 &&
            Attachments.All(a => a != null && a.Id != Guid.Empty && a.Kind is "audio" or "video" or "photo")));
        Rule.Require(Kind != "qr" || Style == null || Style is { FlipX: false, FlipY: false, Zoom: 1, Opacity: 1, Radius: 0, Shadow: false });
        Canvas.CheckColor(Color);
    }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Canvas(Guid Id, int Width, int Height, Element[] Elements, string? Chapter = null, string? Background = null,
    string? Transition = null, Guid? Audio = null, int Schema = 1, Guid? SourceMemory = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PageDetails? Details = null)
{
    public static readonly IReadOnlySet<string> BuiltInFonts = new HashSet<string>(StringComparer.Ordinal)
    {
        "sans-serif", "serif", "monospace",
        "aref-ruqaa", "el-messiri", "amiri", "tajawal", "cairo", "reem-kufi", "marhey", "noto-naskh", "noto-sans-arabic",
        "lora", "inter", "caveat", "playfair-display", "dancing-script", "jetbrains-mono"
    };

    public static Guid? CustomFontAssetId(string? value) =>
        value != null && value.StartsWith("custom:", StringComparison.Ordinal) &&
        Guid.TryParseExact(value[7..], "D", out var id) && id != Guid.Empty
            ? id
            : null;

    public static bool ValidFont(string? value) =>
        value == null || BuiltInFonts.Contains(value) || CustomFontAssetId(value).HasValue;

    public static void CheckColor(string? value) => Rule.Require(value == null || Regex.IsMatch(value, @"\A#[0-9A-Fa-f]{6}\z"), "canvas.color");

    public static PageBackground? TryParseBackground(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Regex.IsMatch(value, @"\A#[0-9A-Fa-f]{6}\z"))
            return new PageBackground("solid", Color: value);
        if (!value.StartsWith('{') || value.Length > 512) return null;
        try
        {
            var bg = JsonSerializer.Deserialize<PageBackground>(value, JsonSerializerOptions.Web);
            if (bg == null) return null;
            bg.Validate();
            return bg;
        }
        catch { return null; }
    }

    public static void CheckBackground(string? value)
    {
        if (value == null) return;
        Rule.Require(TryParseBackground(value) != null, "canvas.color");
    }

    public void Validate()
    {
        Rule.Require(((Schema == 1 && Details == null) || (Schema == 2 && Details is { Volume: >= 0 and <= 1, CoverSide: null or "front" or "back" })) && Id != Guid.Empty && Width is > 0 and <= 10000 && Height is > 0 and <= 10000 && Elements is { Length: <= 500 });
        CheckBackground(Background);
        Rule.Require(Transition is null or "fade" or "turn" or "flip" or "slide" && (Chapter?.Length ?? 0) <= 200);
        Rule.Require(Elements!.Count(e => e?.Panorama == true) <= 1);
        foreach (var item in Elements!)
        {
            Rule.Found(item).Validate();
            Rule.Require(Schema == 2 || item.Style == null && item.Attachments == null);
            if (item.Panorama)
                Rule.Require(Details?.Spread != null && item.Kind == "photo" && item.Style is
                    { Locked: true, Hidden: false, Fit: "cover", Radius: 0, Group: null } &&
                    item.Width == 2 * Width && item.Height == Height && item.Y == 0 && item.Rotation == 0 &&
                    (item.X == 0 || item.X == -Width) && item.SourceField == null && item.Animation == null);
            if (Schema == 2 && item.Kind == "note")
                Rule.Require(!string.IsNullOrWhiteSpace(item.Text) || item.Attachments?.Length > 0);
        }
        Rule.Require(Elements.Select(e => e.Id).Distinct().Count() == Elements.Length, "canvas.duplicate");
    }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Design(string Title, Canvas[] Pages, Guid? Cover = null, string? Theme = null, string? Template = null, Guid? Soundtrack = null,
    string? Description = null, string? Dedication = null, string Size = "A4", bool Landscape = false, string? Language = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Binding? Binding = null)
{
    // Restore or undo a historical V1 checkpoint into a V2 draft.
    // Keep page anchors intact and deterministically disambiguate element IDs formerly local to a page.
    public Design UpgradeLegacy()
    {
        if (Binding != null) return this;
        var used = Pages.Select(p => p.Id).ToHashSet();
        var chapters = new Dictionary<string, Guid>(StringComparer.Ordinal);
        Guid Identity(Guid pageId, Guid elementId, int pageIndex, int elementIndex)
        {
            if (used.Add(elementId)) return elementId;
            for (var attempt = 1; ; attempt++)
            {
                var input = Encoding.UTF8.GetBytes($"{pageId:N}:{elementId:N}:{pageIndex}:{elementIndex}:{attempt}");
                var hash = SHA256.HashData(input);
                var candidate = new Guid(hash.AsSpan(0, 16));
                if (candidate != Guid.Empty && used.Add(candidate)) return candidate;
            }
        }
        var pages = Pages.Select((page, pageIndex) =>
        {
            Guid? chapter = null;
            if (!string.IsNullOrWhiteSpace(page.Chapter))
            {
                chapters.TryAdd(page.Chapter, page.Id);
                chapter = chapters[page.Chapter];
            }
            return page with
            {
                Schema = 2, Details = new(chapter),
                Elements = page.Elements.Select((e, elementIndex) => e with
                {
                    Id = Identity(page.Id, e.Id, pageIndex, elementIndex),
                    Kind = e.Kind == "note" && string.IsNullOrWhiteSpace(e.Text) ? "placeholder" : e.Kind
                }).ToArray()
            };
        }).ToArray();
        return this with
        {
            Pages = pages, Landscape = Size != "square" && Landscape,
            Binding = new(Language == "ar" ? "rtl" : "ltr", chapters.Select(c => new Chapter(c.Value, c.Key)).ToArray())
        };
    }

    public static Design Parse(string json) => JsonSerializer.Deserialize<Design>(json)!;
    public IEnumerable<Guid> MediaIds() => Pages.SelectMany(p => p.Elements.SelectMany(e => (e.Attachments ?? []).Select(a => (Guid?)a.Id).Append(e.Media)).Append(p.Audio)).Append(Cover).Append(Soundtrack)
        .Where(x => x.HasValue).Select(x => x!.Value).Distinct();
    public string Snapshot()
    {
        Rule.Text(Title, 200);
        Rule.Require(Language is null or "ar" or "en" or "mixed", "language.invalid");
        Rule.Require(Size is "A4" or "A5" or "square" && (Description?.Length ?? 0) <= 10000 && (Dedication?.Length ?? 0) <= 2000);
        Rule.Require(Pages is { Length: <= 500 } && (Theme?.Length ?? 0) <= 200 && (Template?.Length ?? 0) <= 200);
        foreach (var page in Pages!) Rule.Found(page).Validate();
        Rule.Require(Pages.Select(x => x.Id).Distinct().Count() == Pages.Length);
        if (Binding == null) Rule.Require(Pages.All(p => p.Schema == 1));
        else
        {
            Rule.Require(Binding is { Direction: "ltr" or "rtl", Volume: >= 0 and <= 1, Chapters.Length: <= 500 }
                && !(Size == "square" && Landscape));
            var chapters = new HashSet<Guid>();
            foreach (var chapter in Binding.Chapters)
            {
                Rule.Require(chapter != null && chapter.Id != Guid.Empty && chapters.Add(chapter.Id));
                Rule.Text(chapter!.Title, 200);
            }
            var identities = new HashSet<Guid>(Pages.Select(p => p.Id));
            var groups = new HashSet<Guid>();
            var spreads = new HashSet<Guid>();
            for (var i = 0; i < Pages.Length; i++)
            {
                var page = Pages[i];
                var detail = Rule.Found(page.Details);
                Rule.Require(page.Schema == 2 && (detail.ChapterId == null || chapters.Contains(detail.ChapterId.Value)));
                Rule.Require(detail.CoverSide == null || detail.Spread == null && detail.ChapterId == null &&
                    (detail.CoverSide == "front" ? i == 0 : i == Pages.Length - 1));
                if (detail.Spread is Guid pair)
                {
                    if (i == 0 || Pages[i - 1].Details?.Spread != pair)
                        Rule.Require(pair != Guid.Empty && spreads.Add(pair) && i + 1 < Pages.Length &&
                            Pages[i + 1].Details?.Spread == pair && page.Width == Pages[i + 1].Width &&
                            page.Height == Pages[i + 1].Height && detail.ChapterId == Pages[i + 1].Details?.ChapterId);
                    else
                    {
                        Rule.Require(i < 2 || Pages[i - 2].Details?.Spread != pair);
                        // Each half must render independently, even for a one-page PDF. The
                        // spread carries a single crop projected onto two physical canvases.
                        var first = Pages[i - 1].Elements.SingleOrDefault(e => e.Panorama);
                        var second = page.Elements.SingleOrDefault(e => e.Panorama);
                        Rule.Require(first == null && second == null ||
                            first != null && second != null && first.Media == second.Media &&
                            first.Style == second.Style && first.Print == second.Print &&
                            first.X == (Binding.Direction == "rtl" ? -page.Width : 0) &&
                            second.X == (Binding.Direction == "rtl" ? 0 : -page.Width));
                    }
                }
                Rule.Require(page.Elements.All(e => identities.Add(e.Id)), "canvas.duplicate");
                foreach (var group in page.Elements.Select(e => e.Style?.Group).OfType<Guid>().Distinct())
                    Rule.Require(groups.Add(group));
            }
            Rule.Require(!groups.Overlaps(identities));
        }
        var json = JsonSerializer.Serialize(this);
        Rule.Require(json.Length <= 4_000_000, "canvas.large", 413);
        return json;
    }
}
