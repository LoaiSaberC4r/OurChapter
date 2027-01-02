using OurChapter.Application.Governance;
namespace OurChapter.Api;

public static class GovernanceRoutes
{
    public static void MapGovernance(this RouteGroupBuilder api)
    {
        api.MapGet("/activity", (int? offset, ISharedActivity h, CancellationToken ct) => h.List(offset ?? 0, ct));
        api.MapGet("/media/{id:guid}/dependencies", (Guid id, Recovery h, CancellationToken ct) => h.References(id, ct));
        var recovery = api.MapGroup("/deleted").WithTags("Recovery");
        recovery.MapGet("/", (int? offset, string? kind, Recovery h, CancellationToken ct) => h.Deleted(offset ?? 0, ct, kind));
        recovery.MapPost("/", (RemovalInput r, Recovery h, CancellationToken ct) => h.Delete(r, ct));
        foreach (var action in new[] { "request", "approve", "reject", "restore" })
            recovery.MapPost("/{id:guid}/" + action, (Guid id, int version, Recovery h, CancellationToken ct) => h.Decide(id, action, version, ct));
        api.MapGet("/privacy/{id:guid}", (Guid id, Recovery h, CancellationToken ct) => h.Privacy(id, ct));
        api.MapPost("/privacy", async (PrivacyInput r, Recovery h, CancellationToken ct) => TypedResults.Accepted((string?)null, await h.Restrict(r, ct)));
        api.MapGet("/catalog", (IAdministration h, CancellationToken ct) => h.Catalog(false, ct));
        api.MapGet("/catalog/assets/{id:guid}", async (Guid id, IAdministration h, CancellationToken ct) => LibraryRoutes.File(await h.ReadCatalogAsset(id, ct)))
            .Download("font/woff2", "font/woff", "font/ttf", "font/otf", "image/png");
        api.MapPost("/support", (string topic, IAdministration h, CancellationToken ct) => h.Support(topic, ct));
        api.MapGet("/support", (int? offset, IAdministration h, CancellationToken ct) => h.Tickets(false, offset ?? 0, ct));
        var admin = api.MapGroup("/admin").WithTags("Administration");
        api.MapGet("/storage/usage", (IOperationsAdmin h, CancellationToken ct) => h.Usage(ct));
        api.MapGet("/storage/breakdown", (IOperationsAdmin h, CancellationToken ct) => h.Usage(ct));
        api.MapGet("/storage/history", (IOperationsAdmin h, CancellationToken ct) => h.History(ct));
        api.MapPost("/media/{id:guid}/regenerate-derivatives", (Guid id, int version, Guid operation, IOperationsAdmin h, CancellationToken ct) =>
            h.Regenerate(id, version, operation, ct));
        var backups = admin.MapGroup("/backups").RequireAuthorization(p => p.RequireClaim("permission", "backup.manage"));
        backups.MapGet("/", (int? offset, IBackups h, CancellationToken ct) => h.List(null, offset ?? 0, ct));
        backups.MapPost("/", async (Guid operation, IBackups h, CancellationToken ct) => TypedResults.Accepted((string?)null, await h.Start(operation, ct)));
        backups.MapGet("/{id:guid}", async (Guid id, IBackups h, CancellationToken ct) => Domain.Rule.Found((await h.List(id, 0, ct)).SingleOrDefault()));
        backups.MapPost("/{id:guid}/verify", async (Guid id, DateTimeOffset? until, IBackups h, CancellationToken ct) => TypedResults.Accepted((string?)null, await h.Verify(id, until, ct)));
        admin.MapGet("/security", (IOperationsAdmin h, CancellationToken ct) => h.Security(ct))
            .RequireAuthorization(p => p.RequireClaim("permission", "security.read"));
        admin.MapPost("/search/rebuild", (Guid space, Guid operation, IOperationsAdmin h, CancellationToken ct) => h.Rebuild(space, operation, ct))
            .RequireAuthorization(p => p.RequireClaim("permission", "search.manage"));
        var storage = admin.MapGroup("/storage").RequireAuthorization(p => p.RequireClaim("permission", "storage.manage"));
        storage.MapGet("/health", (IOperationsAdmin h, CancellationToken ct) => h.Storage(ct));
        storage.MapGet("/reconciliation", (IOperationsAdmin h, CancellationToken ct) => h.Jobs(null, "reconcile", null, 0, ct));
        storage.MapPost("/reconciliation", (Guid operation, IOperationsAdmin h, CancellationToken ct) => h.Reconcile(operation, ct));
        var jobs = admin.MapGroup("/jobs").RequireAuthorization(p => p.RequireClaim("permission", "jobs.manage"));
        jobs.MapGet("/", (string? kind, string? state, int? offset, IOperationsAdmin h, CancellationToken ct) => h.Jobs(null, kind, state, offset ?? 0, ct));
        jobs.MapGet("/{id:guid}", async (Guid id, IOperationsAdmin h, CancellationToken ct) => Domain.Rule.Found((await h.Jobs(id, null, null, 0, ct)).SingleOrDefault()));
        jobs.MapPost("/{id:guid}/cancel", (Guid id, IOperationsAdmin h, CancellationToken ct) => h.Cancel(id, ct));
        var permissions = admin.MapGroup("").RequireAuthorization(p => p.RequireClaim("permission", "permissions.manage"));
        permissions.MapGet("/permissions", (IOperationsAdmin h) => h.Grants());
        permissions.MapGet("/accounts/{id:guid}/permissions", (Guid id, IOperationsAdmin h, CancellationToken ct) => h.Permissions(id, ct));
        permissions.MapPut("/accounts/{id:guid}/permissions", (Guid id, PermissionSet r, IOperationsAdmin h, CancellationToken ct) => h.Assign(id, r, ct));
        admin.MapGet("/couples", (int? offset, IAdministration h, CancellationToken ct) => h.Couples(offset ?? 0, ct))
            .RequireAuthorization(p => p.RequireClaim("permission", "couples.read"));
        admin.MapGet("/health", (int? offset, IAdministration h, CancellationToken ct) => h.Health(offset ?? 0, ct))
            .RequireAuthorization(p => p.RequireClaim("permission", "platform.read"));
        var support = admin.MapGroup("/support").RequireAuthorization(p => p.RequireClaim("permission", "support.manage"));
        support.MapGet("/", (int? offset, IAdministration h, CancellationToken ct) => h.Tickets(true, offset ?? 0, ct));
        support.MapPost("/{id:guid}/resolve", (Guid id, int version, IAdministration h, CancellationToken ct) => h.Close(id, version, ct));
        var settings = admin.MapGroup("/settings").RequireAuthorization(p => p.RequireClaim("permission", "settings.manage"));
        settings.MapGet("/", (IAdministration h, CancellationToken ct) => h.Catalog(true, ct, true));
        settings.MapPost("/", (CatalogInput r, IAdministration h, CancellationToken ct) => h.Publish(null, r with { Kind = "setting" }, ct));
        settings.MapPut("/{id:guid}", (Guid id, CatalogInput r, IAdministration h, CancellationToken ct) => h.Publish(id, r with { Kind = "setting" }, ct));
        var accounts = admin.MapGroup("/accounts").RequireAuthorization(p => p.RequireClaim("permission", "accounts.manage"));
        accounts.MapGet("/", (int? offset, IAdministration h, CancellationToken ct) => h.Accounts(offset ?? 0, ct));
        accounts.MapPut("/{id:guid}/suspension", (Guid id, bool suspended, IAdministration h, CancellationToken ct) => h.Suspend(id, suspended, ct));
        static CatalogInput DesignItem(CatalogInput input)
        {
            Domain.Rule.Require(input.Kind != "setting", "denied", 403);
            return input;
        }
        var catalog = admin.MapGroup("/catalog").RequireAuthorization(p => p.RequireClaim("permission", "catalog.manage"));
        catalog.MapGet("/", (IAdministration h, CancellationToken ct) => h.Catalog(true, ct));
        catalog.MapPost("/", (CatalogInput r, IAdministration h, CancellationToken ct) => h.Publish(null, DesignItem(r), ct));
        catalog.MapPut("/{id:guid}", (Guid id, CatalogInput r, IAdministration h, CancellationToken ct) => h.Publish(id, DesignItem(r), ct));
        catalog.MapPost("/assets", (string kind, bool rightsConfirmed, string? fileName, HttpRequest r, IAdministration h, CancellationToken ct) =>
            h.UploadCatalogAsset(kind, rightsConfirmed, fileName, r.ContentLength, r.Body, ct))
            .Accepts<Stream>("application/octet-stream");
        admin.MapGet("/statistics", (IAdministration h, CancellationToken ct) => h.Stats(ct)).RequireAuthorization(p => p.RequireClaim("permission", "platform.read"));
        admin.MapGet("/stats", (IAdministration h, CancellationToken ct) => h.Stats(ct)).RequireAuthorization(p => p.RequireClaim("permission", "platform.read"));
        admin.MapGet("/audit", (int? offset, IAdministration h, CancellationToken ct) => h.Audit(offset ?? 0, ct)).RequireAuthorization(p => p.RequireClaim("permission", "audit.read"));
        admin.MapPost("/jobs/{id:guid}/retry", (Guid id, IAdministration h, CancellationToken ct) => h.Retry(id, ct)).RequireAuthorization(p => p.RequireClaim("permission", "jobs.retry"));
    }
}
