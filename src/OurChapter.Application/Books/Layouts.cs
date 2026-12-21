using System.Text.Json;
using OurChapter.Domain;
namespace OurChapter.Application.Books;

public sealed record ApplyLayout(Guid Operation, int Version, Guid CatalogId, Guid? Page = null);
public sealed record Palette(string Background, string Text, string Font);

public sealed class Layouts(Studio studio, IStore db) : ISlice
{
    public async Task<Receipt> Apply(Guid book, ApplyLayout command, CancellationToken ct)
    {
        var catalog = Found(await db.Catalog.AsNoTracking().SingleOrDefaultAsync(x => x.Id == command.CatalogId &&
            x.Published && (x.Kind == "template" || x.Kind == "theme"), ct));
        var current = await studio.Get(book, ct);
        var json = Found(catalog.Definition);
        var pages = current.Design.Pages.ToList();
        var options = JsonSerializerOptions.Web;
        var key = $"{catalog.Id}/{catalog.Version}";
        Design next;
        if (catalog.Kind == "template")
        {
            var template = Found(JsonSerializer.Deserialize<Canvas>(json, options));
            template.Validate();
            Require(template.Audio == null && template.Elements.All(e => e.Media == null), "template.external");
            var page = template with { Id = command.Page ?? Guid.NewGuid() };
            if (command.Page == null) pages.Add(page);
            else
            {
                var index = pages.FindIndex(x => x.Id == command.Page);
                Require(index >= 0, "missing", 404);
                pages[index] = page;
            }
            next = current.Design with { Pages = pages.ToArray(), Template = key };
        }
        else
        {
            var palette = Found(JsonSerializer.Deserialize<Palette>(json, options));
            Canvas.CheckColor(palette.Background); Canvas.CheckColor(palette.Text);
            Require(palette.Font is "sans-serif" or "serif" or "monospace");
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
        return await studio.Save(book, new(command.Operation, command.Version, next), ct);
    }
}
