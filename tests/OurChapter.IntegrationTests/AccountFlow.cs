using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using OurChapter.Application.Accounts;
using OurChapter.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{

    [Fact]
    public async Task OtpCooldownExpiryReplacementAndConcurrentConsumption()
    {
        using var c = FreshClient();
        var email = Address();
        var register = new Register(email, password);
        foreach (var attempt in new[] { register, register })
            Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsJsonAsync(Api + "auth/register", attempt, Ct)).StatusCode);
        var proof = new Proof(email, (await app.LastMessage(email)).Split(' ').Last());
        async Task<HttpResponseMessage> Confirm(Proof p) => await c.PostAsJsonAsync(Api + "auth/verify/confirm", p, Ct);
        async Task Request(string address) => (await c.PostAsJsonAsync(Api + "auth/verify/request", new SendCode(address), Ct)).EnsureSuccessStatusCode();
        await Request(Address());
        await Request(email);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var codes = db.Challenges.Where(x => x.Destination == email);
        Assert.Equal(1, await codes.CountAsync(Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Confirm(new(email, "invalid"))).StatusCode);
        Assert.Equal(1, (await codes.SingleAsync(Ct)).Attempts);
        await codes.ExecuteUpdateAsync(s => s.SetProperty(x => x.Issued, DateTimeOffset.UtcNow.AddHours(-1))
            .SetProperty(x => x.Until, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Confirm(proof)).StatusCode);
        await Request(email);
        Assert.Equal(1, await codes.CountAsync(x => x.Closed, Ct));
        var next = new Proof(email, (await app.LastMessage(email)).Split(' ').Last());
        if (next != proof) Assert.Equal(HttpStatusCode.Unauthorized, (await Confirm(proof)).StatusCode);
        var results = await Task.WhenAll(Confirm(next), Confirm(next));
        Assert.Single(results, r => r.IsSuccessStatusCode);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AuthenticatorAndRecoveryCodesRequireFreshProof()
    {
        var email = Address();
        using var c = FreshClient();
        await SignedIn(email, c);
        async Task<string[]> Security(string action, string? code = null)
        {
            var response = await c.PostAsJsonAsync(Api + "account/" + action, new Credentials(password, Code: code), Ct);
            return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<string[]>(Ct))!;
        }
        async Task LoginWith(string? factor, bool allowed)
        {
            var response = await c.PostAsJsonAsync(Api + "auth/login", new Login(email, password, factor), Ct);
            if (!allowed) { Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode); return; }
            var pair = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AuthPair>(Ct);
            c.DefaultRequestHeaders.Authorization = new("Bearer", pair!.AccessToken);
        }
        var totp = new Totp(Base32Encoding.ToBytes(Assert.Single(await Security("setup"))));
        var codes = await Security("enable", totp.ComputeTotp());
        Assert.Equal(10, codes.Distinct().Count());
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            var user = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(Ct);
            var values = await db.UserTokens.Where(t => t.UserId == user).Select(t => t.Value).ToListAsync(Ct);
            Assert.True(values.Count >= 2);
            Assert.All(values, v => Assert.StartsWith("oc:protected:v1:", v));
        }
        await LoginWith(null, false);
        await LoginWith(totp.ComputeTotp(), true);
        await LoginWith(codes[0], true);
        await LoginWith(codes[0], false);
        var fresh = await Security("codes", totp.ComputeTotp());
        await LoginWith(codes[1], false);
        await LoginWith(fresh[0], true);
        await Security("disable", totp.ComputeTotp());
        await LoginWith(null, true);
        var replacement = new Totp(Base32Encoding.ToBytes(Assert.Single(await Security("setup"))));
        var backup = await Security("enable", replacement.ComputeTotp());
        await LoginWith(backup[0], true);
        await Security("recover-factor", backup[1]);
        await LoginWith(null, true);
        Assert.False((await c.GetFromJsonAsync<Profile>(Api + "account", Ct))!.TwoFactor);
    }

    [Fact]
    public async Task ChangedEmailInvalidatesSessionsAndSuspensionDeniesLogin()
    {
        using var c = FreshClient();
        var email = Address();
        var other = Address();
        await SignedIn(email, c);
        (await c.PostAsJsonAsync(Api + "account/email/request", new SendCode(other), Ct)).EnsureSuccessStatusCode();
        var proof = new Proof(other, (await app.LastMessage(other)).Split(' ').Last());
        (await c.PostAsJsonAsync(Api + "account/email/confirm", proof, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync(Api + "account", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync(Api + "auth/login", new Login(email, password), Ct)).StatusCode);
        var pair = await (await c.PostAsJsonAsync(Api + "auth/login", new Login(other, password), Ct)).Content.ReadFromJsonAsync<AuthPair>(Ct);
        c.DefaultRequestHeaders.Authorization = new("Bearer", pair!.AccessToken);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        await db.Users.Where(x => x.Email == other).ExecuteUpdateAsync(s => s.SetProperty(x => x.Suspended, true), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync(Api + "account", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync(Api + "auth/login", new Login(other, password), Ct)).StatusCode);
    }

    [Fact]
    public async Task ConcurrentPasswordChangesHaveOneWinner()
    {
        using var c = FreshClient();
        await SignedIn(Address(), c);
        var changes = await Task.WhenAll(new[] { "a", "b" }.Select(x =>
            c.PostAsJsonAsync(Api + "account/password", new Credentials(password, password + x), Ct)));
        Assert.Single(changes, x => x.IsSuccessStatusCode);
        Assert.Single(changes, x => x.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Unauthorized);
    }
}
