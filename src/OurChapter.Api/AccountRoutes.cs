using System.Security.Claims;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
namespace OurChapter.Api;

public static class AccountRoutes
{
    public static void MapAccounts(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Authentication");
        auth.MapPost("/register", async (Register r, Dispatcher d, CancellationToken ct) =>
        {
            await d.Send<Register, bool>(r, ct);
            return TypedResults.Accepted((string?)null);
        }).AllowAnonymous();
        auth.MapPost("/login", (Login r, IAccounts a, CancellationToken ct) => a.Login(r, ct))
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        auth.MapPost("/refresh", (Rotate r, IAccounts a, CancellationToken ct) => a.Rotate(r, ct)).AllowAnonymous();
        auth.MapPost("/logout", (IAccounts a, CancellationToken ct) => a.Revoke(null, ct));
        foreach (var purpose in new[] { "verify", "reset", "change" })
        {
            var group = api.MapGroup(purpose == "change" ? "/account/email" : "/auth/" + purpose).WithTags("Challenges");
            if (purpose != "change") group.AllowAnonymous();
            group.MapPost("/request", (SendCode r, IAccounts a, CancellationToken ct) => a.Send(purpose, r.Email, ct));
            group.MapPost("/confirm", (Proof r, IAccounts a, CancellationToken ct) => a.Verify(purpose, r, ct));
        }
        var me = api.MapGroup("/me").WithTags("Account");
        me.MapGet("/permissions", (ClaimsPrincipal user) =>
            CurrentUserPermissions.FromClaims(user.FindAll(AdminPermissions.ClaimType).Select(c => c.Value)));
        me.MapGet("/features", (FeatureAvailability features, CancellationToken ct) =>
            features.GetEffective(ct));
        var account = api.MapGroup("/account").WithTags("Account");
        account.MapGet("/", (IAccounts a, CancellationToken ct) => a.Profile(ct));
        account.MapPut("/", (Preferences r, IAccounts a, CancellationToken ct) => a.Update(r, ct));
        account.MapGet("/sessions", (IAccounts a, CancellationToken ct) => a.Devices(ct));
        account.MapDelete("/sessions/{id:guid}", (Guid id, IAccounts a, CancellationToken ct) => a.Revoke(id, ct));
        account.MapPost("/recover-factor", (Credentials r, IAccounts a, CancellationToken ct) => a.Security("recover-factor", r, ct));
        account.MapGet("/history", (IAccounts a, CancellationToken ct) => a.History(ct));
        foreach (var action in new[] { "password", "setup", "enable", "disable", "codes", "delete" })
            account.MapPost("/" + action, (Credentials r, IAccounts a, CancellationToken ct) => a.Security(action, r, ct));
    }
}
