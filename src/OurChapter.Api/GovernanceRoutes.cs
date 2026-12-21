using OurChapter.Application.Governance;
namespace OurChapter.Api;

public static class GovernanceRoutes
{
    public static void MapGovernance(this RouteGroupBuilder api)
    {
        var recovery = api.MapGroup("/deleted").WithTags("Recovery");
        recovery.MapGet("/", (int? offset, Recovery h, CancellationToken ct) => h.Deleted(offset ?? 0, ct));
        recovery.MapPost("/", (RemovalInput r, Recovery h, CancellationToken ct) => h.Delete(r, ct));
        foreach (var action in new[] { "request", "approve", "reject", "restore" })
            recovery.MapPost("/{id:guid}/" + action, (Guid id, int version, Recovery h, CancellationToken ct) => h.Decide(id, action, version, ct));
        api.MapPost("/privacy", async (PrivacyInput r, Recovery h, CancellationToken ct) => TypedResults.Accepted((string?)null, await h.Restrict(r, ct)));
        api.MapGet("/catalog", (IAdministration h, CancellationToken ct) => h.Catalog(false, ct));
        var admin = api.MapGroup("/admin").WithTags("Administration");
        var accounts = admin.MapGroup("/accounts").RequireAuthorization(p => p.RequireClaim("permission", "accounts.manage"));
        accounts.MapGet("/", (int? offset, IAdministration h, CancellationToken ct) => h.Accounts(offset ?? 0, ct));
        accounts.MapPut("/{id:guid}/suspension", (Guid id, bool suspended, IAdministration h, CancellationToken ct) => h.Suspend(id, suspended, ct));
        var catalog = admin.MapGroup("/catalog").RequireAuthorization(p => p.RequireClaim("permission", "catalog.manage"));
        catalog.MapGet("/", (IAdministration h, CancellationToken ct) => h.Catalog(true, ct));
        catalog.MapPost("/", (CatalogInput r, IAdministration h, CancellationToken ct) => h.Publish(null, r, ct));
        catalog.MapPut("/{id:guid}", (Guid id, CatalogInput r, IAdministration h, CancellationToken ct) => h.Publish(id, r, ct));
        admin.MapGet("/stats", (IAdministration h, CancellationToken ct) => h.Stats(ct)).RequireAuthorization(p => p.RequireClaim("permission", "platform.read"));
        admin.MapGet("/audit", (int? offset, IAdministration h, CancellationToken ct) => h.Audit(offset ?? 0, ct)).RequireAuthorization(p => p.RequireClaim("permission", "audit.read"));
        admin.MapPost("/jobs/{id:guid}/retry", (Guid id, IAdministration h, CancellationToken ct) => h.Retry(id, ct)).RequireAuthorization(p => p.RequireClaim("permission", "jobs.retry"));
    }
}
