using OurChapter.Application;
using OurChapter.Application.Library;
using OurChapter.Domain;
namespace OurChapter.Api;

public static class LibraryRoutes
{
    public static IResult File(Download d) => new ProtectedDownload(d);
    private static async Task<Receipt> Save(SaveMemory request, Dispatcher dispatcher, Actor actor, LiveChanges events, CancellationToken ct)
    {
        var saved = await dispatcher.Send<SaveMemory, Receipt>(request, ct);
        await events.Publish(new(actor.Space, saved.Id, saved.Version, request.Id == null ? "created" : "updated"), ct);
        return saved;
    }
    public static void MapLibrary(this RouteGroupBuilder api)
    {
        var space = api.MapGroup("/space").WithTags("Couple");
        space.MapGet("/", (Couples h, CancellationToken ct) => h.Get(ct));
        space.MapPost("/", (Personalize r, Couples h, CancellationToken ct) => h.Create(r, ct));
        space.MapPut("/", (Personalize r, Couples h, CancellationToken ct) => h.Edit(r, ct));
        var invites = api.MapGroup("/invitations").WithTags("Invitations");
        invites.MapGet("/", (Couples h, CancellationToken ct) => h.PendingInvitation(ct));
        invites.MapPost("/", (Invite r, Couples h, CancellationToken ct) => h.Send(r, ct));
        invites.MapPost("/resend", (Couples h, CancellationToken ct) => h.Send(null, ct));
        invites.MapDelete("/", (Couples h, CancellationToken ct) => h.Cancel(ct));
        invites.MapPost("/accept", (Answer r, Couples h, CancellationToken ct) => h.Respond(r, true, ct));
        invites.MapPost("/reject", (Answer r, Couples h, CancellationToken ct) => h.Respond(r, false, ct));
        var media = api.MapGroup("/media").WithTags("Media");
        media.MapPost("/uploads", (Upload[] items, Assets h, CancellationToken ct) => h.Start(items, ct));
        media.MapDelete("/uploads/{id:guid}", (Guid id, Assets h, CancellationToken ct) => h.Cancel(id, ct));
        media.MapPost("/uploads/{id:guid}/retry", (Guid id, Assets h, CancellationToken ct) => h.Retry(id, ct));
        media.MapGet("/uploads/{id:guid}", (Guid id, Assets h, CancellationToken ct) => h.Status(id, ct));
        media.MapPut("/uploads/{id:guid}", (Guid id, long offset, HttpRequest r, Assets h, CancellationToken ct) => h.Append(id, offset, r.ContentLength, r.Body, ct)).Accepts<Stream>("application/octet-stream");
        media.MapGet("/", (int? offset, int? limit, string? kind, bool? voice, string? scope, string? search, DateOnly? from, DateOnly? until, string? sort, Assets h, CancellationToken ct) =>
            h.List(offset ?? 0, ct, limit, kind, voice, scope, search, from, until, sort));
        media.MapGet("/{id:guid}", async (Guid id, bool? preview, bool? original, bool? playback, string? size, Assets h, CancellationToken ct) => File(await h.Read(id, preview ?? false, original ?? false, ct, playback ?? false, size)))
            .MediaDownload("application/pdf", "text/plain", "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
        var categories = api.MapGroup("/categories").WithTags("Categories");
        categories.MapGet("/", (Categories h, CancellationToken ct) => h.List(ct));
        categories.MapGet("/{id:guid}/impact", (Guid id, Categories h, CancellationToken ct) => h.Impact(id, ct));
        categories.MapPut("/reorder", (CategoryReorderInput r, Categories h, CancellationToken ct) => h.Reorder(r, ct));
        categories.MapPost("/{id:guid}/reset", (Guid id, int version, Categories h, CancellationToken ct) => h.Reset(id, version, ct));
        categories.MapGet("/default-image", () => Results.Content(
            """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 300"><rect width="400" height="300" fill="#ffe9db"/><circle cx="255" cy="103" r="44" fill="#f48d65"/><path fill="#527469" d="M0 230L120 115L310 300H0Z"/><path fill="#27635c" d="M0 300L270 170L400 240V300Z"/></svg>""", "image/svg+xml")).Produces<string>(200, "image/svg+xml");
        categories.MapPost("/", (CategoryInput r, Categories h, CancellationToken ct) => h.Save(null, r, ct));
        categories.MapPut("/{id:guid}", (Guid id, CategoryInput r, Categories h, CancellationToken ct) => h.Save(id, r, ct));
        var memories = api.MapGroup("/memories").WithTags("Memories");
        memories.MapPost("/explore", (Explore filter, Dispatcher d, CancellationToken ct) => d.Send<Explore, Page<MemoryCard>>(filter, ct));
        memories.MapPost("/filters", (Explore filter, IExplorerState h) => h.Remember(filter));
        memories.MapGet("/filters/{id:guid}", (Guid id, IExplorerState h, CancellationToken ct) => h.Restore(id, ct));
        memories.MapGet("/", ([AsParameters] Explore filter, Dispatcher d, CancellationToken ct) => d.Send<Explore, Page<MemoryCard>>(filter, ct));
        memories.MapGet("/{id:guid}", (Guid id, Memories h, CancellationToken ct) => h.Get(id, ct));
        memories.MapPost("/", (MemoryContent r, Guid? operation, Dispatcher d, Actor a, LiveChanges events, CancellationToken ct) => Save(new(null, 0, r, operation), d, a, events, ct));
        memories.MapPut("/{id:guid}", (Guid id, int version, MemoryContent r, Dispatcher d, Actor a, LiveChanges events, CancellationToken ct) => Save(new(id, version, r), d, a, events, ct));
    }
}
