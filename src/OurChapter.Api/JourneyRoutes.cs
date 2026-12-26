using OurChapter.Application.Journey;
namespace OurChapter.Api;

public static class JourneyRoutes
{
    public static void MapJourney(this RouteGroupBuilder api)
    {
        var capsule = api.MapGroup("/capsules").WithTags("Time capsules");
        capsule.MapPost("/", (DraftCapsule r, Capsules h, CancellationToken ct) => h.Draft(r, ct));
        capsule.MapPut("/{id:guid}", (Guid id, DraftCapsule r, Capsules h, CancellationToken ct) => h.Draft(r, ct, id));
        capsule.MapGet("/", (int? offset, Capsules h, CancellationToken ct) => h.List(ct, offset ?? 0));
        capsule.MapPost("/{id:guid}/seal", (Guid id, int version, Capsules h, CancellationToken ct) => h.Seal(id, version, ct));
        capsule.MapGet("/{id:guid}/contents", (Guid id, Capsules h, CancellationToken ct) => h.Open(id, ct));
        capsule.MapGet("/{id:guid}/media/{file:guid}", async (Guid id, Guid file, Capsules h, CancellationToken ct) => LibraryRoutes.File(await h.Read(id, file, ct)))
            .MediaDownload();
        api.MapPost("/journey/places", (PlaceSearch r, Journey h, CancellationToken ct) => h.Places(r.Search, r.Offset, r.Pins, ct));
        api.MapPost("/journey/pin", (PinSearch r, Journey h, CancellationToken ct) => h.Pin(r, ct));
        api.MapGet("/journey/places", (string? search, int? offset, bool? pins, Journey h, CancellationToken ct) => h.Places(search, offset ?? 0, pins ?? false, ct));
        api.MapGet("/notifications/push", (IPush h) => h.Configuration());
        api.MapGet("/journey", (Journey h, CancellationToken ct) => h.Stats(ct));
        api.MapGet("/journey/review/{year:int}", (int year, int? offset, Journey h, CancellationToken ct) => h.Review(year, offset ?? 0, ct));
        api.MapGet("/journey/{mode}", (string mode, int? year, string? location, int? offset, Journey h, CancellationToken ct) => h.Discover(mode, year, location, offset ?? 0, ct));
        var collaboration = api.MapGroup("/interactions").WithTags("Collaboration");
        collaboration.MapPost("/", (InteractionInput r, Interactions h, CancellationToken ct) => h.Create(r, ct));
        collaboration.MapGet("/", (Guid target, string resource, int? offset, Interactions h, CancellationToken ct) => h.List(target, resource, offset ?? 0, ct));
        collaboration.MapPut("/{id:guid}", (Guid id, CommentEdit r, Interactions h, CancellationToken ct) => h.Edit(id, r, ct));
        collaboration.MapDelete("/{id:guid}", (Guid id, int? version, Interactions h, CancellationToken ct) => h.Remove(id, version, ct));
        api.MapPost("/notifications/push", (Subscribe r, IPush h, Application.Library.IAtomic a, CancellationToken ct) => a.Run(() => h.OptIn(r, ct), ct));
        api.MapPost("/notifications/push/reconcile", (Subscribe r, IPush h, Application.Library.IAtomic a, CancellationToken ct) =>
            a.Run(() => h.Reconcile(r, ct), ct));
        api.MapDelete("/notifications/push/{id:guid}", (Guid id, IPush h, CancellationToken ct) => h.OptOut(id, ct));
        api.MapGet("/notifications", (bool? unread, int? offset, Interactions h, CancellationToken ct) => h.Inbox(unread ?? false, offset ?? 0, ct));
        api.MapGet("/notifications/{id:guid}/target", (Guid id, NotificationLinks h, CancellationToken ct) => h.Resolve(id, ct));
        api.MapGet("/notifications/unread", (Interactions h, CancellationToken ct) => h.Unread(ct));
        api.MapPost("/notifications/read-all", (Interactions h, CancellationToken ct) => h.ReadAll(ct));
        api.MapDelete("/notifications/{id:guid}", (Guid id, Interactions h, CancellationToken ct) => h.Dismiss(id, ct));
        api.MapPost("/notifications/{id:guid}/read", (Guid id, Interactions h, CancellationToken ct) => h.Read(id, ct));
    }
}
