using OurChapter.Application.Governance;
namespace OurChapter.Api;

public static class GovernanceRoutes
{
    public static void MapGovernance(this RouteGroupBuilder api)
    {
        api.MapGet("/activity", (int? offset, ISharedActivity h, CancellationToken ct) => h.List(offset ?? 0, ct));
        api.MapGet("/media/{id:guid}/dependencies", (Guid id, Recovery h, CancellationToken ct) => h.References(id, ct));
        var recovery = api.MapGroup("/deleted").WithTags("Recovery");
        recovery.MapGet("/", (int? offset, Recovery h, CancellationToken ct) => h.Deleted(offset ?? 0, ct));
        recovery.MapPost("/", (RemovalInput r, Recovery h, CancellationToken ct) => h.Delete(r, ct));
        foreach (var action in new[] { "request", "approve", "reject", "restore" })
            recovery.MapPost("/{id:guid}/" + action, (Guid id, int version, Recovery h, CancellationToken ct) => h.Decide(id, action, version, ct));
        api.MapPost("/privacy", async (PrivacyInput r, Recovery h, CancellationToken ct) => TypedResults.Accepted((string?)null, await h.Restrict(r, ct)));
        api.MapGet("/catalog", (IAdministration h, CancellationToken ct) => h.Catalog(false, ct));
        api.MapPost("/support", (string topic, IAdministration h, CancellationToken ct) => h.Support(topic, ct));
        api.MapGet("/support", (int? offset, IAdministration h, CancellationToken ct) => h.Tickets(false, offset ?? 0, ct));
        var admin = api.MapGroup("/admin").WithTags("Administration");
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
        admin.MapGet("/stats", (IAdministration h, CancellationToken ct) => h.Stats(ct)).RequireAuthorization(p => p.RequireClaim("permission", "platform.read"));
        admin.MapGet("/audit", (int? offset, IAdministration h, CancellationToken ct) => h.Audit(offset ?? 0, ct)).RequireAuthorization(p => p.RequireClaim("permission", "audit.read"));
        admin.MapPost("/jobs/{id:guid}/retry", (Guid id, IAdministration h, CancellationToken ct) => h.Retry(id, ct)).RequireAuthorization(p => p.RequireClaim("permission", "jobs.retry"));
    }
}
