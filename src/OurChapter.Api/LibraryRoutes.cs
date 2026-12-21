using OurChapter.Application;
using OurChapter.Application.Library;
using OurChapter.Domain;
namespace OurChapter.Api;

public static class LibraryRoutes
{
    public static IResult File(Download d) => Results.Stream(d.Stream, d.ContentType, d.FileName, enableRangeProcessing: true);
    public static void MapLibrary(this RouteGroupBuilder api)
    {
        var space = api.MapGroup("/space").WithTags("Couple");
        space.MapGet("/", (Couples h, CancellationToken ct) => h.Get(ct));
        space.MapPost("/", (Personalize r, Couples h, CancellationToken ct) => h.Create(r, ct));
        space.MapPut("/", (Personalize r, Couples h, CancellationToken ct) => h.Edit(r, ct));
        var invites = api.MapGroup("/invitations").WithTags("Invitations");
        invites.MapPost("/", (Invite r, Couples h, CancellationToken ct) => h.Send(r, ct));
        invites.MapPost("/resend", (Couples h, CancellationToken ct) => h.Send(null, ct));
        invites.MapDelete("/", (Couples h, CancellationToken ct) => h.Cancel(ct));
        invites.MapPost("/accept", (Answer r, Couples h, CancellationToken ct) => h.Respond(r, true, ct));
        invites.MapPost("/reject", (Answer r, Couples h, CancellationToken ct) => h.Respond(r, false, ct));
        var media = api.MapGroup("/media").WithTags("Media");
        media.MapPost("/uploads", (Upload[] items, Assets h, CancellationToken ct) => h.Start(items, ct));
        media.MapGet("/uploads/{id:guid}", (Guid id, Assets h, CancellationToken ct) => h.Status(id, ct));
        media.MapPut("/uploads/{id:guid}", (Guid id, long offset, HttpRequest r, Assets h, CancellationToken ct) => h.Append(id, offset, r.ContentLength, r.Body, ct)).Accepts<Stream>("application/octet-stream");
        media.MapGet("/", (int? offset, Assets h, CancellationToken ct) => h.List(offset ?? 0, ct));
        media.MapGet("/{id:guid}", async (Guid id, bool? preview, bool? original, Assets h, CancellationToken ct) => File(await h.Read(id, preview ?? false, original ?? false, ct)));
        var categories = api.MapGroup("/categories").WithTags("Categories");
        categories.MapGet("/", (Categories h, CancellationToken ct) => h.List(ct));
        categories.MapPost("/", (CategoryInput r, Categories h, CancellationToken ct) => h.Save(null, r, ct));
        categories.MapPut("/{id:guid}", (Guid id, CategoryInput r, Categories h, CancellationToken ct) => h.Save(id, r, ct));
        var memories = api.MapGroup("/memories").WithTags("Memories");
        memories.MapGet("/", ([AsParameters] Explore filter, Dispatcher d, CancellationToken ct) => d.Send<Explore, Page<MemoryCard>>(filter, ct));
        memories.MapGet("/{id:guid}", (Guid id, Memories h, CancellationToken ct) => h.Get(id, ct));
        memories.MapPost("/", (MemoryContent r, Dispatcher d, CancellationToken ct) => d.Send<SaveMemory, Receipt>(new(null, 0, r), ct));
        memories.MapPut("/{id:guid}", (Guid id, int version, MemoryContent r, Dispatcher d, CancellationToken ct) => d.Send<SaveMemory, Receipt>(new(id, version, r), ct));
    }
}
