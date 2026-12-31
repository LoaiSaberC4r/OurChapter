using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Domain;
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

    public static TheoryData<string[], bool, string[]> CurrentUserPermissionCases() => new()
    {
        { [], false, [] },
        { AdminPermissions.All, true, AdminPermissions.All },
        { ["catalog.manage", "platform.read"], true, ["platform.read", "catalog.manage"] },
        { ["search.manage"], true, ["search.manage"] },
        { ["catalog.manage", "catalog.manage", "unsupported.claim", ""], true, ["catalog.manage"] }
    };

    [Theory]
    [MemberData(nameof(CurrentUserPermissionCases))]
    public async Task CurrentUserPermissionsReturnsAuthoritativeGrantsWithoutMembership(
        string[] assignedClaims, bool expectedIsAdmin, string[] expectedPermissions)
    {
        using var anonymous = FreshClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Api + "me/permissions", Ct)).StatusCode);

        using var client = FreshClient();
        await SignedIn(Address(), client);
        var profile = (await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        Assert.Null(profile.SpaceId);

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            foreach (var claim in assignedClaims)
                db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = profile.Id, ClaimType = AdminPermissions.ClaimType, ClaimValue = claim });
            await db.SaveChangesAsync(Ct);
        }

        var response = await client.GetAsync(Api + "me/permissions", Ct);
        response.EnsureSuccessStatusCode();
        Assert.Contains("private", response.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);

        var body = (await response.Content.ReadFromJsonAsync<CurrentUserPermissions>(Ct))!;
        Assert.Equal(expectedIsAdmin, body.IsAdmin);
        Assert.Equal(expectedPermissions, body.Permissions);

        using (var verifyScope = app.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            Assert.False(await db.Audits.AnyAsync(a => a.UserId == profile.Id && a.Action.StartsWith("admin.attempt."), Ct));
        }
    }

    [Fact]
    public async Task CurrentUserFeaturesMatchesEffectiveEnforcementAndPreservesReplay()
    {
        using var anonymous = FreshClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Api + "me/features", Ct)).StatusCode);

        using var client = FreshClient();
        await SignedIn(Address(), client);
        var profile = (await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        Assert.Null(profile.SpaceId);

        var createdSettingIds = new List<Guid>();
        try
        {
            // Clean slate for settings during this test
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var existing = await db.Catalog.Where(c => c.Kind == "setting").ToListAsync(Ct);
                if (existing.Count > 0)
                {
                    db.Catalog.RemoveRange(existing);
                    await db.SaveChangesAsync(Ct);
                }
            }

            // Missing settings -> all enabled
            var initialResponse = await client.GetAsync(Api + "me/features", Ct);
            initialResponse.EnsureSuccessStatusCode();
            Assert.Contains("private", initialResponse.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Contains("no-store", initialResponse.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Equal(new CurrentUserFeatures(true, true, true), await initialResponse.Content.ReadFromJsonAsync<CurrentUserFeatures>(Ct));

            // Unpublished disabled setting + legacy invalid JSON + unknown key -> still enabled
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var unpublished = CatalogItem.Create("setting", "Bulk Draft", "العمليات مسودة", """{"key":"bulk","enabled":false}""");
                unpublished.Update(1, "Bulk Draft", "العمليات مسودة", """{"key":"bulk","enabled":false}""", false);
                var legacy = CatalogItem.Create("setting", "Legacy", "قديم", "not-valid-json");
                var unknown = CatalogItem.Create("setting", "Other", "أخرى", """{"key":"other","enabled":false}""");
                var enabledImport = CatalogItem.Create("setting", "Import On", "استيراد مفعل", """{"key":"import","enabled":true}""");
                db.Catalog.AddRange(unpublished, legacy, unknown, enabledImport);
                createdSettingIds.AddRange([unpublished.Id, legacy.Id, unknown.Id, enabledImport.Id]);
                await db.SaveChangesAsync(Ct);
            }
            Assert.Equal(new CurrentUserFeatures(true, true, true), await client.GetFromJsonAsync<CurrentUserFeatures>(Api + "me/features", Ct));

            // Create a space to verify operation enforcement + replay idempotency agreement
            var memoryId = Guid.NewGuid();
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var space = Space.Start("Feature Test Space", Guid.NewGuid(), new(2025, 1, 1));
                db.Spaces.Add(space);
                db.Members.Add(space.Founder(profile.Id));
                await db.SaveChangesAsync(Ct);
            }

            // Start a bulk operation while enabled so we can verify replay survives subsequent disabling
            var replayOpKey = Guid.NewGuid();
            var replayRequest = new BulkRequest(replayOpKey, "export", [new Selection(memoryId, 1)]);
            var firstReceipt = await Create(client, "memories/bulk-operations", replayRequest);

            // Publish conflicting duplicate settings for generation (enabled=true + enabled=false) and disable bulk
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var genOn = CatalogItem.Create("setting", "Gen On", "توليد مفعل", """{"key":"generation","enabled":true}""");
                var genOff = CatalogItem.Create("setting", "Gen Off", "توليد معطل", """{"key":"generation","enabled":false}""");
                var bulkOff = CatalogItem.Create("setting", "Bulk Off", "مجمعة معطلة", """{"key":"bulk","enabled":false}""");
                db.Catalog.AddRange(genOn, genOff, bulkOff);
                createdSettingIds.AddRange([genOn.Id, genOff.Id, bulkOff.Id]);
                await db.SaveChangesAsync(Ct);
            }

            // Endpoint reflects conflicting duplicate published disable + published bulk disable
            Assert.Equal(new CurrentUserFeatures(false, true, false), await client.GetFromJsonAsync<CurrentUserFeatures>(Api + "me/features", Ct));

            // New bulk operation is rejected with 409 feature.disabled
            var rejected = await client.PostAsJsonAsync(Api + "memories/bulk-operations",
                new BulkRequest(Guid.NewGuid(), "export", [new Selection(memoryId, 1)]), Ct);
            Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
            using (var doc = JsonDocument.Parse(await rejected.Content.ReadAsByteArrayAsync(Ct)))
                Assert.Equal("feature.disabled", doc.RootElement.GetProperty("code").GetString());

            // Previously created operation key replays cleanly despite bulk now being disabled
            var replayedReceipt = await Create(client, "memories/bulk-operations", replayRequest);
            Assert.Equal(firstReceipt.Id, replayedReceipt.Id);
        }
        finally
        {
            if (createdSettingIds.Count > 0)
            {
                using var cleanup = app.Services.CreateScope();
                var db = cleanup.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var rows = await db.Catalog.Where(c => createdSettingIds.Contains(c.Id)).ToListAsync(Ct);
                db.Catalog.RemoveRange(rows);
                await db.SaveChangesAsync(Ct);
            }
        }
    }

    [Fact]
    public async Task CurrentUserCapabilitiesEnforceRevocationIsolationAndExistingContracts()
    {
        using var adminClient = FreshClient();
        var (_, adminTokens) = await SignedIn(Address(), adminClient);
        var adminProfile = (await adminClient.GetFromJsonAsync<Profile>(Api + "account", Ct))!;

        using var targetClient = FreshClient();
        var targetEmail = Address();
        var (_, targetTokens) = await SignedIn(targetEmail, targetClient);
        var targetProfile = (await targetClient.GetFromJsonAsync<Profile>(Api + "account", Ct))!;

        Assert.False(string.IsNullOrWhiteSpace(adminTokens.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(targetTokens.RefreshToken));
        Assert.Equal(targetEmail.ToUpperInvariant(), targetProfile.Email.ToUpperInvariant());

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            db.UserClaims.AddRange(
                new IdentityUserClaim<Guid> { UserId = adminProfile.Id, ClaimType = AdminPermissions.ClaimType, ClaimValue = AdminPermissions.PermissionsManage },
                new IdentityUserClaim<Guid> { UserId = adminProfile.Id, ClaimType = AdminPermissions.ClaimType, ClaimValue = "catalog.manage" },
                new IdentityUserClaim<Guid> { UserId = targetProfile.Id, ClaimType = AdminPermissions.ClaimType, ClaimValue = "catalog.manage" });
            await db.SaveChangesAsync(Ct);
        }

        // Target sees own grant, cannot query admin's permissions via query parameters, and cannot hit admin/permissions
        var beforeRevoke = (await targetClient.GetFromJsonAsync<CurrentUserPermissions>(
            Api + $"me/permissions?userId={adminProfile.Id}&email={adminProfile.Email}", Ct))!;
        Assert.True(beforeRevoke.IsAdmin);
        Assert.Equal(["catalog.manage"], beforeRevoke.Permissions);
        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.GetAsync(Api + "admin/accounts/" + adminProfile.Id + "/permissions", Ct)).StatusCode);

        // Authorized administrator revokes catalog.manage from target
        var currentSet = (await adminClient.GetFromJsonAsync<PermissionSet>(Api + "admin/accounts/" + targetProfile.Id + "/permissions", Ct))!;
        (await adminClient.PutAsJsonAsync(
            Api + "admin/accounts/" + targetProfile.Id + "/permissions",
            new PermissionSet([], currentSet.Version), Ct)).EnsureSuccessStatusCode();

        // Next authoritative request immediately reflects revocation and admin catalog endpoint is denied
        var afterRevoke = (await targetClient.GetFromJsonAsync<CurrentUserPermissions>(Api + "me/permissions", Ct))!;
        Assert.False(afterRevoke.IsAdmin);
        Assert.Empty(afterRevoke.Permissions);
        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.GetAsync(Api + "admin/catalog", Ct)).StatusCode);

        // Revoked session is denied 401 on both capability endpoints
        (await targetClient.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await targetClient.GetAsync(Api + "me/permissions", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await targetClient.GetAsync(Api + "me/features", Ct)).StatusCode);
    }
}
