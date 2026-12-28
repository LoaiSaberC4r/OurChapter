using OurChapter.Application.Publishing;
namespace OurChapter.Api;

public sealed record PreviewRequest(Guid Operation, string Size, bool Landscape = false, Guid? Page = null, bool PageNumbers = false, int? Revision = null);

public static class PublishingRoutes
{
    public static void MapPublishing(this RouteGroupBuilder api)
    {
        var exports = api.MapGroup("/exports").WithTags("Exports");
        exports.MapGet("/books/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.Recent(id, ct));
        exports.MapPost("/", async (OutputRequest r, Publishing h, CancellationToken ct) =>
        {
            var receipt = await h.Queue(r, ct);
            return TypedResults.Accepted("/api/v1/exports/" + receipt.Id, receipt);
        });
        exports.MapGet("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.Status(id, ct));
        exports.MapDelete("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.Revoke(id, ct));
        exports.MapGet("/{id:guid}/download", async (Guid id, Publishing h, CancellationToken ct) => LibraryRoutes.File(await h.Download(id, ct)))
            .Download("application/zip", "application/pdf");
        api.MapPost("/books/{id:guid}/preview", (Guid id, PreviewRequest r, Publishing h, CancellationToken ct) =>
            h.Queue(new(r.Operation, "pdf", id, new(r.Size, r.Landscape, false, r.Page is Guid page ? [page] : null, r.PageNumbers, Preview: true), r.Revision), ct));
        var qr = api.MapGroup("/qr").WithTags("QR");
        qr.MapPost("/", (ReferenceRequest r, Publishing h, CancellationToken ct) => h.CreateQr(r, ct));
        qr.MapPut("/{id:guid}", (Guid id, Retarget r, Publishing h, CancellationToken ct) => h.UpdateQr(id, r, ct));
        qr.MapGet("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.Target(id, ct));
        qr.MapGet("/{id:guid}/image", async (Guid id, Publishing h, CancellationToken ct) => LibraryRoutes.File(await h.Code(id, ct)))
            .Download("image/png");
        qr.MapDelete("/{id:guid}", (Guid id, Publishing h, CancellationToken ct) => h.RevokeQr(id, ct));
    }
}
