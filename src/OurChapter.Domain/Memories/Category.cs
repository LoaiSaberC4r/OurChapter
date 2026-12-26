using System.Text.Json;
namespace OurChapter.Domain;

public sealed record CategoryStyle(string? Icon = null, string? Color = null, string? Description = null, string? Artwork = null)
{
    public void Validate()
    {
        Rule.Require(Category.ValidColor(Color) && (Description?.Length ?? 0) <= 2000 && (Icon?.Length ?? 0) <= 64, "category.style");
        if (Artwork is null) return;
        Rule.Require(Artwork.StartsWith("data:image/png;base64,", StringComparison.Ordinal) && Artwork.Length <= 65536 &&
            Convert.TryFromBase64String(Artwork[22..], new byte[49152], out var length) && length > 24 &&
            Convert.FromBase64String(Artwork[22..]).AsSpan().StartsWith(new byte[] { 137,80,78,71,13,10,26,10 }), "category.style");
    }
    public static CategoryStyle Parse(string? json)
    {
        var style = json == null ? new() : JsonSerializer.Deserialize<CategoryStyle>(json, JsonSerializerOptions.Web) ?? new();
        style.Validate();
        return style;
    }
}
public sealed class Category : Recoverable
{
    private Category() { }
    public string Name { get; private set; } = "";
    public string? Arabic { get; private set; }
    public Guid? Image { get; private set; }
    public string? Icon { get; private set; }
    public string? Color { get; private set; }
    public string? Description { get; private set; }
    public int Position { get; private set; }
    public bool Hidden { get; private set; }
    public string? DefaultName { get; private set; }
    public string? DefaultArabic { get; private set; }
    public int? DefaultPosition { get; private set; }
    public string? DefaultStyle { get; private set; }
    public static bool ValidColor(string? color) => color == null || color.Length == 7 && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);
    public static Category Copy(Guid space, CatalogItem item, int position)
    {
        var copy = Create(space, item.English, item.Arabic, null, position);
        copy.DefaultName = item.English;
        copy.DefaultArabic = item.Arabic;
        copy.DefaultPosition = position;
        copy.DefaultStyle = item.Definition;
        copy.Apply(CategoryStyle.Parse(item.Definition));
        return copy;
    }
    public static Category Create(Guid space, string name, string? arabic, Guid? image, int position, bool hidden = false, CategoryStyle? style = null)
    {
        Rule.Require(position >= 0);
        var item = new Category { SpaceId = space, Name = Rule.Text(name, 120), Arabic = arabic, Image = image, Position = position, Hidden = hidden };
        item.Apply(style ?? new());
        return item;
    }
    private void Apply(CategoryStyle style)
    {
        style.Validate();
        Icon = style.Icon; Color = style.Color; Description = style.Description;
    }
    public void Edit(int version, string name, Guid? image, int position, bool hidden, CategoryStyle? style = null)
    {
        Rule.Require(Deleted == null && position >= 0);
        Advance(version);
        if (name != Name && name != Arabic) { Name = Rule.Text(name, 120); Arabic = null; }
        Image = image; Position = position; Hidden = hidden;
        Apply(style ?? new());
    }
    public void Reorder(int version, int position)
    {
        Rule.Require(Deleted == null && position >= 0);
        Expect(version);
        if (Position != position)
        {
            Position = position;
            Version++;
        }
    }
    public void Reset(int version)
    {
        Rule.Require(DefaultName != null && Deleted == null, "category.custom", 409);
        Advance(version);
        Name = DefaultName!; Arabic = DefaultArabic; Image = null; Position = DefaultPosition!.Value; Hidden = false;
        Apply(CategoryStyle.Parse(DefaultStyle));
    }
    public void RemoveImage() { Image = null; Version++; }
}
