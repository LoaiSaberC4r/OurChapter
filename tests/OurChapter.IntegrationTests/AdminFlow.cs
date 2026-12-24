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
}
