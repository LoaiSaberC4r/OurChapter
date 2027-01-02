using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Domain;
using OurChapter.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task AdministrativeWritesRequireTheirOwnPermissionAndLeaveAnAudit()
    {
        using var c = FreshClient();
        using var other = FreshClient();
        await SignedIn(Address(), c);
        await SignedIn(Address(), other);
        var admin = (await c.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var subject = (await other.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var ticket = await Create(other, "support?topic=privacy", new { });
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var job = new Job { UserId = subject, Target = Guid.NewGuid(), Kind = "deliver", Due = DateTimeOffset.UtcNow, Failed = true, Attempts = 5 };
        var sample = CatalogItem.Create("font", "Sample", "مثال", null);
        var setting = CatalogItem.Create("setting", "Option", "خيار", null);
        db.AddRange(job, sample, setting);
        await db.SaveChangesAsync(Ct);
        var url = Api + "admin/";
        var content = new CatalogInput("font", "Test", "اختبار", Version: 1);
        var actions = new (string Grant, string Name, Func<Task<HttpResponseMessage>> Run)[]
        {
            ("catalog.manage", "catalog", () => c.PostAsJsonAsync(url + "catalog", content, Ct)),
            ("catalog.manage", "catalog", () => c.PutAsJsonAsync(url + "catalog/" + sample.Id, content, Ct)),
            ("settings.manage", "catalog", () => c.PostAsJsonAsync(url + "settings", content, Ct)),
            ("settings.manage", "catalog", () => c.PutAsJsonAsync(url + "settings/" + setting.Id, content, Ct)),
            ("support.manage", "resolve", () => c.PostAsync(url + "support/" + ticket.Id + "/resolve?version=1", null, Ct)),
            ("accounts.manage", "suspend", () => c.PutAsync(url + "accounts/" + subject + "/suspension?suspended=true", null, Ct)),
            ("accounts.manage", "reactivate", () => c.PutAsync(url + "accounts/" + subject + "/suspension?suspended=false", null, Ct)),
            ("jobs.retry", "retry", () => c.PostAsync(url + "jobs/" + job.Id + "/retry", null, Ct))
        };
        var grants = actions.Select(x => x.Grant).Append("audit.read").Append("platform.read").Append("couples.read").Distinct();
        foreach (var grant in grants)
        {
            var claim = new IdentityUserClaim<Guid> { ClaimType = "permission", ClaimValue = grant, UserId = admin };
            db.UserClaims.Add(claim);
            await db.SaveChangesAsync(Ct);
            foreach (var action in actions)
            {
                using var result = await action.Run();
                if (action.Grant == grant) result.EnsureSuccessStatusCode();
                else Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
            }
            db.UserClaims.Remove(claim);
            await db.SaveChangesAsync(Ct);
        }
        foreach (var group in actions.GroupBy(x => x.Name))
        {
            var name = "admin." + group.Key;
            Assert.Equal(group.Count(), await db.Audits.CountAsync(x => x.UserId == admin && x.Action == name, Ct));
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync(Api + "account", Ct)).StatusCode);
        Assert.True(await db.Users.AnyAsync(u => u.Id == subject && !u.Suspended, Ct));
        Assert.True(await db.Jobs.AnyAsync(x => x.Id == job.Id && x.Attempts == 0 && !x.Failed, Ct));
        Assert.DoesNotContain((await c.GetFromJsonAsync<CatalogView[]>(Api + "catalog", Ct))!, x => x.Kind == "setting");
    }

    [Fact]
    public async Task RetiredTemplatesRemainInSavedDesignsWithoutPrivateReferences()
    {
        using var editor = FreshClient();
        using var owner = FreshClient();
        await SignedIn(Address(), editor);
        var admin = (await editor.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var (_, _, memory) = await WithMemory(owner);
        var book = await Create(owner, "books/quick", new QuickBook(Guid.NewGuid(), "saved", [memory.Id]));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        db.UserClaims.Add(new IdentityUserClaim<Guid> { ClaimType = "permission", ClaimValue = "catalog.manage", UserId = admin });
        await db.SaveChangesAsync(Ct);
        var template = new Canvas(Guid.NewGuid(), 500, 500, [new(Guid.NewGuid(), "text", 0, 0, 400, 80, 1, Text: "ذكرى")]);
        var data = new CatalogInput("template", "Sample", "تجربة", JsonSerializer.Serialize(template));
        var catalog = "admin/catalog";
        var invalid = data with { Definition = JsonSerializer.Serialize(template with { SourceMemory = memory.Id }) };
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PostAsJsonAsync(Api + catalog, invalid, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PostAsJsonAsync(Api + catalog, data with { Kind = "theme", Definition = "{}" }, Ct)).StatusCode);
        var valid = await Create(editor, catalog, data);
        var palette = new Palette("#abcdef", "#000000", "serif");
        var theme = data with { Kind = "theme", Definition = JsonSerializer.Serialize(palette) };
        var color = await Create(editor, catalog, theme);
        var path = "books/" + book.Id;
        var layout = path + "/layout";
        var apply = new ApplyLayout(Guid.NewGuid(), 1, valid.Id);
        var revision = await Create(owner, layout, apply);
        await Create(owner, layout, new ApplyLayout(Guid.NewGuid(), revision.Version, color.Id));
        foreach (var (receipt, input) in new[] { (valid, data), (color, theme) })
        {
            (await editor.PutAsJsonAsync(Api + catalog + "/" + receipt.Id, input with { Version = 1, Published = false }, Ct)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsJsonAsync(Api + layout, new ApplyLayout(Guid.NewGuid(), 3, receipt.Id), Ct)).StatusCode);
        }
        Assert.Equal(revision, await Create(owner, layout, apply));
        var saved = (await owner.GetFromJsonAsync<BookView>(Api + path, Ct))!;
        Assert.Equal(3, saved.Version);
        Assert.Equal(2, saved.Design.Pages.Length);
        var page = saved.Design.Pages.Last();
        Assert.Equal(palette.Background, page.Background);
        Assert.Equal("ذكرى", page.Elements.Single().Text);
        Assert.Equal("serif", page.Elements.Single().Font);
        foreach (var kind in new[] { "frame", "decoration", "sticker", "background", "font" })
        {
            var definition = kind switch
            {
                "background" => "#AABBCC",
                "font" => "monospace",
                _ => JsonSerializer.Serialize(new Element(Guid.NewGuid(), kind, 20, 30, 80, 70, 4,
                    Icon: kind == "frame" ? "ellipse" : "heart", Color: "#990011"))
            };
            var input = data with { Kind = kind, Definition = definition, RightsConfirmed = true };
            var item = await Create(editor, catalog, input);
            var command = new ApplyLayout(Guid.NewGuid(), saved.Version, item.Id, page.Id);
            await Create(owner, layout, command);
            (await editor.PutAsJsonAsync(Api + catalog + "/" + item.Id, input with { Version = 1, Published = false }, Ct)).EnsureSuccessStatusCode();
            saved = (await owner.GetFromJsonAsync<BookView>(Api + path, Ct))!;
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsJsonAsync(Api + layout,
                command with { Operation = Guid.NewGuid(), Version = saved.Version }, Ct)).StatusCode);
        }
        var decorated = saved.Design.Pages.Last();
        Assert.Equal("#AABBCC", decorated.Background);
        Assert.Equal("monospace", decorated.Elements.First().Font);
        Assert.Equal(new[] { "oval-frame", "heart", "heart" }, decorated.Elements.Skip(1).Select(e => e.Primitive()));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync(Api + path, Ct)).StatusCode);
    }

    [Fact]
    public async Task RichCatalogAssetsCustomFontsThemesAndBackgroundsWorkEndToEnd()
    {
        using var adminClient = FreshClient();
        using var userClient = FreshClient();
        await SignedIn(Address(), adminClient);
        var adminId = (await adminClient.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var (_, _, memory) = await WithMemory(userClient);
        var book = await Create(userClient, "books/quick", new QuickBook(Guid.NewGuid(), "Rich Catalog Book", [memory.Id]));

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            db.UserClaims.Add(new IdentityUserClaim<Guid> { ClaimType = "permission", ClaimValue = "catalog.manage", UserId = adminId });
            await db.SaveChangesAsync(Ct);
        }

        // 1. Reject invalid font magic bytes and missing rights confirmation
        using (var badContent = new ByteArrayContent("not-a-valid-font-payload"u8.ToArray()))
        {
            badContent.Headers.ContentType = new("application/octet-stream");
            Assert.Equal(HttpStatusCode.BadRequest,
                (await adminClient.PostAsync(Api + "admin/catalog/assets?kind=font&rightsConfirmed=true&fileName=bad.woff2", badContent, Ct)).StatusCode);
        }

        var woff2Bytes = new byte[64];
        "wOF2"u8.CopyTo(woff2Bytes);
        using (var noRights = new ByteArrayContent(woff2Bytes))
        {
            noRights.Headers.ContentType = new("application/octet-stream");
            Assert.Equal(HttpStatusCode.BadRequest,
                (await adminClient.PostAsync(Api + "admin/catalog/assets?kind=font&rightsConfirmed=false&fileName=test.woff2", noRights, Ct)).StatusCode);
        }

        // 2. Upload valid custom font and verify authenticated download + publishing + theme reference
        CatalogAssetView fontAsset;
        using (var fontPayload = new ByteArrayContent(woff2Bytes))
        {
            fontPayload.Headers.ContentType = new("application/octet-stream");
            var upRes = await adminClient.PostAsync(Api + "admin/catalog/assets?kind=font&rightsConfirmed=true&fileName=DiwaniCustom.woff2", fontPayload, Ct);
            upRes.EnsureSuccessStatusCode();
            fontAsset = (await upRes.Content.ReadFromJsonAsync<CatalogAssetView>(Ct))!;
        }
        Assert.Equal("font", fontAsset.Kind);
        Assert.Equal("font/woff2", fontAsset.Mime);

        var downloadedFont = await userClient.GetAsync(Api + $"catalog/assets/{fontAsset.Id}", Ct);
        downloadedFont.EnsureSuccessStatusCode();
        Assert.Equal(woff2Bytes, await downloadedFont.Content.ReadAsByteArrayAsync(Ct));

        var customFontKey = $"custom:{fontAsset.Id:D}";
        var publishedFont = await Create(adminClient, "admin/catalog",
            new CatalogInput("font", "Custom Diwani", "ديواني مخصص", customFontKey, Published: true, RightsConfirmed: true));

        // 3. Publish enhanced theme with accent + headingFont + pattern referencing the custom font
        var richPalette = new Palette("#120D2C", "#F8F7FF", customFontKey, Accent: "#FDE68A", HeadingFont: "aref-ruqaa", Pattern: "starfield");
        var publishedTheme = await Create(adminClient, "admin/catalog",
            new CatalogInput("theme", "Custom Starlight", "نجمة مخصصة", JsonSerializer.Serialize(richPalette, JsonSerializerOptions.Web), Published: true));

        // 4. Publish gradient background & rich SVG frame & custom PNG artwork sticker
        var gradBg = new PageBackground("gradient", From: "#140E33", To: "#2E1A5E", Direction: "linear", Angle: 145);
        var publishedBg = await Create(adminClient, "admin/catalog",
            new CatalogInput("background", "Custom Aurora", "شفق مخصص", JsonSerializer.Serialize(gradBg, JsonSerializerOptions.Web), Published: true));

        var polaroidEl = new Element(Guid.NewGuid(), "frame", 60, 80, 320, 380, 8, Icon: "polaroid", Color: "#FDE68A");
        var publishedFrame = await Create(adminClient, "admin/catalog",
            new CatalogInput("frame", "Gold Polaroid", "بولارويد ذهبي", JsonSerializer.Serialize(polaroidEl, JsonSerializerOptions.Web), Published: true));

        var samplePngDataUri = Infrastructure.Persistence.Seeding.Data.DefaultCategorySeedData.LoadArtworkDataUri("01-our-first-moments.png");
        var pngBytes = Convert.FromBase64String(samplePngDataUri["data:image/png;base64,".Length..]);
        CatalogAssetView artAsset;
        using (var artPayload = new ByteArrayContent(pngBytes))
        {
            artPayload.Headers.ContentType = new("application/octet-stream");
            var upArt = await adminClient.PostAsync(Api + "admin/catalog/assets?kind=artwork&rightsConfirmed=true&fileName=custom-sticker.png", artPayload, Ct);
            upArt.EnsureSuccessStatusCode();
            artAsset = (await upArt.Content.ReadFromJsonAsync<CatalogAssetView>(Ct))!;
        }
        Assert.Equal("artwork", artAsset.Kind);
        Assert.Equal("image/png", artAsset.Mime);

        var customStickerEl = new Element(Guid.NewGuid(), "sticker", 120, 120, 180, 180, 9, Icon: $"asset:{artAsset.Id:D}", Color: "#FDE68A");
        var publishedSticker = await Create(adminClient, "admin/catalog",
            new CatalogInput("sticker", "Custom Seal", "ختم مخصص", JsonSerializer.Serialize(customStickerEl, JsonSerializerOptions.Web), Published: true, RightsConfirmed: true));

        // 5. Apply custom theme, gradient background, polaroid frame, custom sticker, and custom font to a couple's book
        var loaded = (await userClient.GetFromJsonAsync<BookView>(Api + $"books/{book.Id}", Ct))!;
        var pageId = loaded.Design.Pages.First().Id;
        var v = loaded.Version;
        foreach (var catId in new[] { publishedTheme.Id, publishedBg.Id, publishedFrame.Id, publishedSticker.Id, publishedFont.Id })
        {
            var r = await Create(userClient, $"books/{book.Id}/layout", new ApplyLayout(Guid.NewGuid(), v, catId, pageId));
            v = r.Version;
        }
        var finalBook = (await userClient.GetFromJsonAsync<BookView>(Api + $"books/{book.Id}", Ct))!;
        var finalPage = finalBook.Design.Pages.First();
        Assert.Contains("\"gradient\"", finalPage.Background);
        Assert.Contains(finalPage.Elements, e => e.Kind == "frame" && e.Primitive() == "polaroid");
        Assert.Contains(finalPage.Elements, e => e.Kind == "sticker" && e.CustomAssetId() == artAsset.Id);
        Assert.Contains(finalPage.Elements, e => e.Kind == "text" && e.Font == customFontKey);
    }
}
