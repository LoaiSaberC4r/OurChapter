using System.Text.Json;
using System.Text.RegularExpressions;
namespace OurChapter.Domain;

public sealed record Element(Guid Id, string Kind, double X, double Y, double Width, double Height, int Layer,
    double Rotation = 0, string? Text = null, Guid? Media = null, string? Color = null, string? Font = null, double FontSize = 18,
    string Alignment = "start", string? Link = null, string? Animation = null, string? Icon = null, bool Loop = false, bool Autoplay = false,
    string? SourceField = null, Guid? Qr = null, bool Print = true, bool Bold = false, bool Italic = false,
    bool ContinueAcrossPages = false, string? PrintFallback = null, double Volume = 1)
{
    // Schema 1 stores the artwork itself (a named primitive or literal glyphs)
    // in Icon. Never interpret this field as markup, a URL or a live catalog ID.
    public string? Primitive() => Kind switch
    {
        "frame" => Icon is "ellipse" or "round" ? "oval-frame" : "frame",
        "shape" or "sticker" or "decoration" => Icon switch
        {
            "rectangle" or "ellipse" or "triangle" or "diamond" or "star" or "heart" => Icon,
            null or "" when Kind == "shape" => "rectangle",
            null or "" when Text == null => Kind == "sticker" ? "star" : "flourish",
            _ => null
        },
        _ => null
    };

    public void Validate()
    {
        Rule.Require(Id != Guid.Empty && Kind is "text" or "photo" or "video" or "audio" or "frame" or "sticker" or "decoration" or "note" or "shape" or "date" or "qr" or "placeholder");
        Rule.Require((Kind == "qr") == Qr.HasValue && (!Qr.HasValue || Qr != Guid.Empty && Width == Height && Rotation == 0 && Link == null), "qr.invalid");
        Rule.Require((PrintFallback?.Length ?? 0) <= 500 && SourceField is null or "title" or "date" or "description" or "primary");
        Rule.Require(X is >= -10000 and <= 10000 && Y is >= -10000 and <= 10000 && Width is > 0 and <= 10000 && Height is > 0 and <= 10000 &&
            Rotation is >= -360 and <= 360 && FontSize is >= 4 and <= 512 && Alignment is "start" or "center" or "end", "canvas.bounds");
        Rule.Require(Kind is not ("photo" or "video" or "audio") ? Media == null : Media.HasValue);
        Rule.Require(Font is null or "sans-serif" or "serif" or "monospace" && (Text?.Length ?? 0) <= 20000 && (Icon?.Length ?? 0) <= 128);
        Rule.Require(Volume is >= 0 and <= 1, "playback.volume");
        Rule.Require(Animation is null or "fade" or "slide" or "zoom" or "pulse");
        Rule.Require(Link == null || Uri.TryCreate(Link, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo == "");
        Canvas.CheckColor(Color);
    }
}
public sealed record Canvas(Guid Id, int Width, int Height, Element[] Elements, string? Chapter = null, string? Background = null,
    string? Transition = null, Guid? Audio = null, int Schema = 1, Guid? SourceMemory = null)
{
    public static void CheckColor(string? value) => Rule.Require(value == null || Regex.IsMatch(value, @"\A#[0-9A-Fa-f]{6}\z"), "canvas.color");
    public void Validate()
    {
        Rule.Require(Schema == 1 && Id != Guid.Empty && Width is > 0 and <= 10000 && Height is > 0 and <= 10000 && Elements is { Length: <= 500 });
        CheckColor(Background);
        Rule.Require(Transition is null or "fade" or "turn" or "flip" or "slide" && (Chapter?.Length ?? 0) <= 200);
        foreach (var item in Elements!) Rule.Found(item).Validate();
        Rule.Require(Elements.Select(e => e.Id).Distinct().Count() == Elements.Length, "canvas.duplicate");
    }
}
public sealed record Design(string Title, Canvas[] Pages, Guid? Cover = null, string? Theme = null, string? Template = null, Guid? Soundtrack = null,
    string? Description = null, string? Dedication = null, string Size = "A4", bool Landscape = false, string? Language = null)
{
    public static Design Parse(string json) => JsonSerializer.Deserialize<Design>(json)!;
    public IEnumerable<Guid> MediaIds() => Pages.SelectMany(p => p.Elements.Select(x => x.Media).Append(p.Audio)).Append(Cover).Append(Soundtrack)
        .Where(x => x.HasValue).Select(x => x!.Value).Distinct();
    public string Snapshot()
    {
        Rule.Text(Title, 200);
        Rule.Require(Language is null or "ar" or "en" or "mixed", "language.invalid");
        Rule.Require(Size is "A4" or "A5" or "square" && (Description?.Length ?? 0) <= 10000 && (Dedication?.Length ?? 0) <= 2000);
        Rule.Require(Pages is { Length: <= 500 } && (Theme?.Length ?? 0) <= 200 && (Template?.Length ?? 0) <= 200);
        foreach (var page in Pages!) Rule.Found(page).Validate();
        Rule.Require(Pages.Select(x => x.Id).Distinct().Count() == Pages.Length);
        var json = JsonSerializer.Serialize(this);
        Rule.Require(json.Length <= 4_000_000, "canvas.large", 413);
        return json;
    }
}
