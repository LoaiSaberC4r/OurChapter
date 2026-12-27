using System.Text.Json;
using OurChapter.Domain;
namespace OurChapter.Application.Books;

public sealed record ApplyLayout(Guid Operation, int Version, Guid CatalogId, Guid? Page = null);
public sealed record FeatureSwitch(string Key, bool? Enabled);
public sealed record Palette(string Background, string Text, string Font);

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
            Require(definition is "sans-serif" or "serif" or "monospace", "catalog.definition");
            return;
        }
        if (kind is "background" or "sticker" or "decoration" or "frame" && definition != null)
        {
            if (kind == "background") Canvas.CheckColor(definition);
            else
            {
                var element = Found(JsonSerializer.Deserialize<Element>(definition, JsonSerializerOptions.Web));
                element.Validate();
                Require(element.Kind == kind && element.Link == null && element.Media == null && element.Qr == null &&
                    element.SourceField == null && element.Icon?.Length is > 0 and <= 32, "catalog.definition");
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

    private static Palette Theme(string json)
    {
        var palette = JsonSerializer.Deserialize<Palette>(json, JsonSerializerOptions.Web) ?? throw new Rule("catalog.definition");
        Require(palette.Background != null && palette.Text != null && palette.Font is "sans-serif" or "serif" or "monospace",
            "catalog.definition");
        Canvas.CheckColor(palette.Background);
        Canvas.CheckColor(palette.Text);
        return palette;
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
            next = current.Design with
            {
                Theme = key,
                Pages = pages.Select(page => page with
                {
                    Background = palette.Background,
                    Elements = page.Elements.Select(e => e.Kind == "text" ? e with { Font = palette.Font, Color = palette.Text } : e).ToArray()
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
