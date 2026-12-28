using OurChapter.Application;
using OurChapter.Application.Books;
using OurChapter.Application.Library;
using OurChapter.Domain;
namespace OurChapter.Api;

public static class BookRoutes
{
    public static void MapBooks(this RouteGroupBuilder api)
    {
        var books = api.MapGroup("/books").WithTags("Books");
        books.MapPost("/search", (ShelfQuery r, Studio h, CancellationToken ct) => h.Search(r, ct));
        books.MapGet("/automatic", ([AsParameters] Explore filter, Dispatcher d, CancellationToken ct) => d.Send<Explore, Page<MemoryCard>>(filter with { View = "book" }, ct));
        books.MapGet("/", (bool? draft, int? offset, Studio h, CancellationToken ct) => h.List(draft, offset ?? 0, ct));
        books.MapGet("/{id:guid}", (Guid id, Studio h, CancellationToken ct) => h.Get(id, ct));
        books.MapPost("/", (NewBook r, Studio h, CancellationToken ct) => h.Create(r, ct));
        books.MapPost("/quick", (QuickBook r, Studio h, CancellationToken ct) => h.Quick(r, ct));
        books.MapPost("/{id:guid}/duplicate", (Guid id, Guid operation, Studio h, CancellationToken ct) => h.Copy(id, operation, ct));
        books.MapGet("/{id:guid}/pages/{page:guid}/source", (Guid id, Guid page, SourceChanges h, CancellationToken ct) => h.Preview(id, page, ct));
        books.MapPost("/{id:guid}/pages/{page:guid}/source", (Guid id, Guid page, RefreshSource r, SourceChanges h, CancellationToken ct) => h.Apply(id, page, r, ct));
        books.MapPost("/{id:guid}/revisions/{number:int}/restore", (Guid id, int number, Transition r, SourceChanges h, CancellationToken ct) => h.Restore(id, number, r, ct));
        books.MapGet("/playback", (Actor actor) => new {
            rights = Application.Publishing.MediaRights.For(actor.Language), requiresGesture = true, exclusiveAudio = true, pauseSoundtrackDuringPageAudio = true,
            resumePreviousSoundtrack = true, volume = new { minimum = 0, maximum = 1, initial = 1 }, loop = true,
            animations = new[] { "fade", "slide", "zoom", "pulse" }, videoThumbnail = "?preview=true", playback = "?playback=true", transitions = new[] { "flip", "slide", "fade" } });
        books.MapPost("/{id:guid}/layout", (Guid id, ApplyLayout r, Layouts h, CancellationToken ct) => h.Apply(id, r, ct));
        books.MapPut("/{id:guid}/canvas", (Guid id, BookEdit r, Studio h, CancellationToken ct) => h.Save(id, r, ct));
        books.MapPut("/{id:guid}/pages", (Guid id, PageEdit r, Studio h, CancellationToken ct) => h.Page(id, r, ct));
        books.MapGet("/{id:guid}/pages/{page:guid}", (Guid id, Guid page, int? revision, BookPages h, CancellationToken ct) => h.Get(id, page, revision ?? 0, ct));
        books.MapGet("/{id:guid}/manifest", (Guid id, int? revision, BookPages h, CancellationToken ct) => h.Index(id, revision ?? 0, ct));
        books.MapPut("/{id:guid}/bookmark", (Guid id, Anchor r, BookPages h, CancellationToken ct) => h.Mark(id, r, ct));
        books.MapGet("/{id:guid}/chapters", async (Guid id, Studio h, CancellationToken ct) =>
        {
            var design = (await h.Get(id, ct)).Design;
            if (design.Binding != null)
            {
                var groups = design.Binding.Chapters.Select(c => new
                {
                    id = (Guid?)c.Id,
                    title = (string?)c.Title,
                    pages = design.Pages.Where(p => p.Details?.ChapterId == c.Id).Select(p => p.Id)
                }).ToList();
                var unassigned = design.Pages.Where(p => p.Details?.ChapterId == null && p.Details?.CoverSide == null).Select(p => p.Id).ToArray();
                if (unassigned.Length > 0) groups.Add(new { id = (Guid?)null, title = (string?)null, pages = (IEnumerable<Guid>)unassigned });
                return groups;
            }
            return design.Pages.GroupBy(p => p.Chapter).Select(g => new { id = (Guid?)null, title = g.Key, pages = g.Select(p => p.Id) }).ToList();
        });
        foreach (var action in new[] { "finalize", "reopen", "undo", "redo" })
            books.MapPost("/{id:guid}/" + action, (Guid id, Transition r, Studio h, CancellationToken ct) => h.Change(id, action, r, ct));
        books.MapGet("/{id:guid}/revisions", (Guid id, int? after, Studio h, CancellationToken ct) => h.History(id, after ?? 0, ct));
        books.MapGet("/{id:guid}/revisions/{number:int}", (Guid id, int number, Studio h, CancellationToken ct) => h.Revision(id, number, ct));
    }
}
