using System.Text.Json;
using System.Text.Json.Serialization;
using OurChapter.Domain;
namespace OurChapter.Application.Books;

public sealed record ApplyLayout(Guid Operation, int Version, Guid CatalogId, Guid? Page = null);
public sealed record FeatureSwitch(string Key, bool? Enabled);
public sealed record Palette(
    string Background,
    string Text,
    string Font,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Accent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HeadingFont = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pattern = null);

public sealed class Layouts(Studio studio, IStore db) : ISlice
{
    public static void ValidateCatalog(string kind, string? definition)
    {
        if (kind == "setting" && definition != null)
        {
            var settings = JsonSerializer.Deserialize<FeatureSwitch>(definition, JsonSerializerOptions.Web);
            Require(settings is { Enabled: not null, Key: "generation" or "import" or "bulk" }, "catalog.definition");
            return;
        }
        if (kind == "font" && definition != null)
        {
            Require(!string.IsNullOrWhiteSpace(definition) && Canvas.ValidFont(definition), "catalog.definition");
            return;
        }
        if (kind is "background" or "sticker" or "decoration" or "frame" && definition != null)
        {
            if (kind == "background") Canvas.CheckBackground(definition);
            else
            {
                var element = Found(JsonSerializer.Deserialize<Element>(definition, JsonSerializerOptions.Web));
                element.Validate();
                Require(element.Kind == kind && element.Link == null && element.Media == null && element.Qr == null &&
                    element.SourceField == null && element.Icon?.Length is > 0 and <= 48, "catalog.definition");
            }
            return;
        }
        if (kind == "space-theme" && definition != null) _ = Theme(definition);
        if (kind is not ("template" or "theme")) return;
        Require(!string.IsNullOrWhiteSpace(definition), "catalog.definition");
        if (kind == "template") _ = Template(definition!);
        else _ = Theme(definition!);
    }

    private static Canvas Template(string json)
    {
        var template = JsonSerializer.Deserialize<Canvas>(json, JsonSerializerOptions.Web) ?? throw new Rule("catalog.definition");
        template.Validate();
        Require(template.Audio == null && template.SourceMemory == null &&
            template.Elements.All(e => e.Media == null && e.Qr == null && e.SourceField == null && e.Attachments == null && e.Link == null && e.Kind != "note"), "template.external");
        return template;
    }

    internal static Canvas Bind(Canvas current, string definition)
    {
        var template = Template(definition);
        var slots = template.Elements.Where(e => e.Kind is "placeholder" or "text" or "date").ToList();
        var elements = new List<Element>();
        foreach (var item in current.Elements)
        {
            var slot = slots.FirstOrDefault(e => e.Kind == item.Kind || e.Kind == "placeholder" && item.Kind == "photo");
            if (slot == null || item.Style?.Locked == true) { elements.Add(item); continue; }
            slots.Remove(slot);
            elements.Add(item with { X = slot.X * current.Width / template.Width, Y = slot.Y * current.Height / template.Height,
                Width = slot.Width * current.Width / template.Width, Height = slot.Height * current.Height / template.Height });
        }
        elements.AddRange(template.Elements.Where(e => e.Kind is not ("placeholder" or "text" or "date"))
            .Select(e => e with { Id = Guid.NewGuid() }));
        return current with { Background = template.Background ?? current.Background, Elements = elements.ToArray() };
    }

    public static Palette Theme(string json)
    {
        var palette = JsonSerializer.Deserialize<Palette>(json, JsonSerializerOptions.Web) ?? throw new Rule("catalog.definition");
        Require(palette.Background != null && palette.Text != null &&
            !string.IsNullOrWhiteSpace(palette.Font) && Canvas.ValidFont(palette.Font) &&
            (palette.HeadingFont == null || (!string.IsNullOrWhiteSpace(palette.HeadingFont) && Canvas.ValidFont(palette.HeadingFont))) &&
            (palette.Pattern == null || palette.Pattern == "none" || PageBackground.SupportedPatterns.Contains(palette.Pattern)),
            "catalog.definition");
        Canvas.CheckBackground(palette.Background);
        Canvas.CheckColor(palette.Text);
        Canvas.CheckColor(palette.Accent);
        return palette;
    }

    private static string ResolveThemeBackground(Palette palette)
    {
        if (string.IsNullOrEmpty(palette.Pattern) || palette.Pattern == "none") return palette.Background;
        if (palette.Background.StartsWith('{')) return palette.Background;
        return JsonSerializer.Serialize(
            new PageBackground("pattern", Color: palette.Background, Pattern: palette.Pattern, Ink: palette.Accent ?? palette.Text),
            JsonSerializerOptions.Web);
    }

    public async Task<Receipt> Apply(Guid book, ApplyLayout command, CancellationToken ct)
    {
        var hash = Library.Operations.Fingerprint(command);
        if (await studio.Duplicate(book, command.Operation, "save", hash, ct) is { } prior) return prior;
        var catalog = Found(await db.Catalog.AsNoTracking().SingleOrDefaultAsync(x => x.Id == command.CatalogId &&
            x.Published && (x.Kind == "template" || x.Kind == "theme" || x.Kind == "frame" ||
            x.Kind == "sticker" || x.Kind == "decoration" || x.Kind == "background" || x.Kind == "font"), ct));
        var current = await studio.Get(book, ct);
        var json = Found(catalog.Definition);
        var pages = current.Design.Pages.ToList();
        var key = $"{catalog.Id}/{catalog.Version}";
        Design next;
        if (catalog.Kind == "template")
        {
            var template = Template(json);
            var page = template with { Id = command.Page ?? Guid.NewGuid() };
            if (command.Page == null) pages.Add(current.Design.Binding == null ? page : page with { Schema = 2, Details = new() });
            else
            {
                var index = pages.FindIndex(x => x.Id == command.Page);
                Require(index >= 0, "missing", 404);
                pages[index] = Bind(pages[index], json);
            }
            next = current.Design with { Pages = pages.ToArray(), Template = key };
        }
        else if (catalog.Kind == "theme")
        {
            var palette = Theme(json);
            var pageBg = ResolveThemeBackground(palette);
            next = current.Design with
            {
                Theme = key,
                Pages = pages.Select(page => page with
                {
                    Background = pageBg,
                    Elements = page.Elements.Select(e => e.Kind switch
                    {
                        "text" => e with
                        {
                            Font = e.FontSize >= 24 && palette.HeadingFont != null ? palette.HeadingFont : palette.Font,
                            Color = palette.Text
                        },
                        "date" => e with { Font = palette.Font, Color = palette.Accent ?? palette.Text },
                        "frame" or "decoration" when palette.Accent != null => e with { Color = palette.Accent },
                        _ => e
                    }).ToArray()
                }).ToArray()
            };
        }
        else
        {
            // Copy a validated definition into one page. Later retirement or
            // editing of the catalog entry cannot change this saved revision.
            ValidateCatalog(catalog.Kind, json);
            var index = pages.FindIndex(p => p.Id == command.Page);
            Require(index >= 0, "missing", 404);
            var page = pages[index];
            pages[index] = catalog.Kind switch
            {
                "background" => page with { Background = json },
                "font" => page with { Elements = page.Elements.Select(e =>
                    e.Kind is "text" or "date" ? e with { Font = json } : e).ToArray() },
                _ => page with { Elements = [.. page.Elements,
                    JsonSerializer.Deserialize<Element>(json, JsonSerializerOptions.Web)! with { Id = Guid.NewGuid() }] }
            };
            next = current.Design with { Pages = pages.ToArray() };
        }
        return await studio.Save(book, new(command.Operation, command.Version, next), null, hash, ct, catalog);
    }
}
