using System.Text.Json;
using OurChapter.Application.Publishing;

namespace OurChapter.Application.Books;

internal static class LayoutPreview
{
    // Validate the rendered pages inside the same transaction that changes the book.
    internal static async Task RequireReady(IStore db, Actor actor, Guid book, Guid preview, Design proposed, DateTimeOffset now, CancellationToken ct)
    {
        var export = await db.Publications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == preview && x.Kind == "pdf" &&
            x.UserId == actor.User && x.SpaceId == actor.Space && x.Target == book && x.State == "ready" && x.Until > now, ct);
        Require(export != null, "print.preview", 409);
        var print = JsonSerializer.Deserialize<PrintSettings>(export!.Options)!;
        Require(print.Size == proposed.Size && print.Landscape == proposed.Landscape &&
            (print.IncludeCovers != false || proposed.Pages.All(p => p.Details?.CoverSide == null)) &&
            (print.Pages == null || proposed.Pages.All(p => print.Pages.Contains(p.Id))), "print.preview", 409);
        var json = await db.Revisions.Where(r => r.SpaceId == actor.Space && r.BookId == book && r.Number == export.Revision)
            .Select(r => r.Snapshot).SingleOrDefaultAsync(ct);
        Require(json != null, "print.preview", 409);
        var historical = await RevisionHistory.Read(db, actor.Space, book, export.Revision!.Value, json!, ct);
        if (historical.Binding == null && proposed.Binding != null)
            historical = historical.UpgradeLegacy();
        var rendered = await Studio.AvailableDesign(db, actor.Space, historical, ct);
        Require(JsonSerializer.Serialize(rendered.Pages) == JsonSerializer.Serialize(proposed.Pages), "print.preview", 409);
    }
}
