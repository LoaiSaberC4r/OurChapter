using OurChapter.Application.Publishing;
namespace OurChapter.Api;

public static class PublishingRoutes
{
    public static void MapPublishing(this RouteGroupBuilder api)
    {
        var exports = api.MapGroup("/exports").WithTags("Exports");
        exports.MapPost("/", async (OutputRequest r, Publishing h, CancellationToken ct) =>
        {
            var receipt = await h.Queue(r, ct);
            return TypedResults.Accepted("/api/v1/exports/" + receipt.Id, receipt);
        });
        exports.MapGet("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.Status(id, ct));
        exports.MapDelete("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.Revoke(id, ct));
        exports.MapGet("/{id:guid}/download", async (Guid id, Publishing h, CancellationToken ct) => LibraryRoutes.File(await h.Download(id, ct)));
        var qr = api.MapGroup("/qr").WithTags("QR");
        qr.MapPost("/", (ReferenceRequest r, Publishing h, CancellationToken ct) => h.CreateQr(r, ct));
        qr.MapGet("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.Target(id, ct));
        qr.MapGet("/{id:guid}/image", async (Guid id, Publishing h, CancellationToken ct) => LibraryRoutes.File(await h.Code(id, ct)));
        qr.MapDelete("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.RevokeQr(id, ct));
    }
}
