using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Infrastructure.Persistence;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task AdminPermissionsAreIndependentAndSupportIsMetadataOnly()
    {
        using var client = FreshClient();
        await SignedIn(Address(), client);
        var profile = (await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        var ticket = await Create(client, "support?topic=media", new { });
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var permissions = new Dictionary<string, string>
        {
            ["couples"] = "couples.read", ["catalog"] = "catalog.manage", ["accounts"] = "accounts.manage",
            ["settings"] = "settings.manage", ["audit"] = "audit.read", ["support"] = "support.manage",
            ["health"] = "platform.read", ["stats"] = "platform.read"
        };
        foreach (var (route, grant) in permissions)
        {
            var url = Api + "admin/" + route;
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url, Ct)).StatusCode);
            var claim = new IdentityUserClaim<Guid> { ClaimType = "permission", ClaimValue = grant, UserId = profile.Id };
            db.UserClaims.Add(claim);
            await db.SaveChangesAsync(Ct);
            var result = (await client.GetAsync(url, Ct)).EnsureSuccessStatusCode();
            var json = await result.Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain("snapshot", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("passwordHash", json, StringComparison.OrdinalIgnoreCase);
            if (route == "catalog") Assert.Equal(HttpStatusCode.Forbidden,
                (await client.PostAsJsonAsync(url, new CatalogInput("setting", "sample", "مثال"), Ct)).StatusCode);
            if (route == "support")
                (await client.PostAsync(url + "/" + ticket.Id + "/resolve?version=1", null, Ct)).EnsureSuccessStatusCode();
            db.UserClaims.Remove(claim);
            await db.SaveChangesAsync(Ct);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(Api + "admin/jobs/" + Guid.NewGuid() + "/retry", null, Ct)).StatusCode);
        var own = await client.GetFromJsonAsync<TicketView[]>(Api + "support", Ct);
        Assert.True(Assert.Single(own!).Closed);
        var later = await client.GetFromJsonAsync<Profile>(Api + "account", Ct);
        Assert.Equal(profile.Id, later!.Id);
    }
    [Theory]
    [InlineData("ar", "أدخل")]
    [InlineData("en", "Enter")]
    public async Task LocalizedValidationKeepsStableFields(string language, string text)
    {
        using var c = FreshClient();
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        var res = await c.PostAsJsonAsync(Api + "auth/register", new Register("invalid", "short"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        using var body = JsonDocument.Parse(await res.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("invalid", body.RootElement.GetProperty("code").GetString());
        Assert.Contains(text, body.RootElement.GetProperty("errors").GetProperty("Email")[0].GetString());
        Assert.All(ApiErrors(), pair =>
        {
            Assert.Contains(pair.Arabic, ch => ch >= '\u0600' && ch <= '\u06ff');
            Assert.NotEqual(pair.English, pair.Arabic);
        });
        static IEnumerable<(string English, string Arabic)> ApiErrors() => OurChapter.Api.Errors.Catalog.Values;
    }
    [Fact]
    public async Task TransferRechecksAuthorizationAtEachBoundary()
    {
        var bytes = new byte[512 * 1024];
        var allowed = true;
        await using var stream = new OurChapter.Api.CheckedReadStream(new MemoryStream(bytes), _ => Task.FromResult(allowed));
        Assert.Equal(256 * 1024, await stream.ReadAsync(bytes.AsMemory(), Ct));
        allowed = false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => stream.ReadAsync(bytes.AsMemory(), Ct).AsTask());
    }
}
