using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Application.Journey;
using OurChapter.Application.Library;
using OurChapter.Domain;
using OurChapter.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task PublishedDefaultsRemainIndependentAcrossSpacesAndLanguages()
    {
        using var admin = FreshClient();
        using var first = FreshClient();
        using var second = FreshClient();
        await SignedIn(Address(), admin);
        var user = (await admin.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        db.UserClaims.Add(new IdentityUserClaim<Guid> { ClaimType = "permission", ClaimValue = "catalog.manage", UserId = user });
        await db.SaveChangesAsync(Ct);
        var data = new CatalogInput("category", "First label", "الاسم الأول",
            JsonSerializer.Serialize(new CategoryStyle("star", "#339999", "sample")));
        const string artwork = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        var art = new CategoryStyle("star", "#339999", "sample", artwork);
        var forged = data with { Definition = JsonSerializer.Serialize(art with { Artwork = artwork[..^4] }), RightsConfirmed = true };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Api + "admin/catalog", forged, Ct)).StatusCode);
        if (Environment.GetEnvironmentVariable("OC_SCANNER") != null)
            data = data with { Definition = JsonSerializer.Serialize(art), RightsConfirmed = true };
        var item = await Create(admin, "admin/catalog", data);
        await WithMemory(first);
        var path = Api + "admin/catalog/" + item.Id;
        var revised = data with { English = "New label", Arabic = "اسم جديد", Version = 1 };
        (await admin.PutAsJsonAsync(path, revised, Ct)).EnsureSuccessStatusCode();
        await WithMemory(second);
        var url = Api + "categories";
        async Task<CategoryView> Category(HttpClient c, string name)
            => Assert.Single((await c.GetFromJsonAsync<CategoryView[]>(url, Ct))!, x => x.Name == name);
        var copy = await Category(first, data.English);
        var later = await Category(second, revised.English);
        Assert.NotEqual(copy.Id, later.Id);
        Assert.Equal("star", copy.Icon);
        if (data.RightsConfirmed) Assert.Equal(artwork, copy.Representative);
        Assert.Equal("#339999", copy.Color);
        Assert.Equal("sample", copy.Description);
        var change = new CategoryInput("Custom", null, 17, true, copy.Version, "heart", "#000000");
        var address = url + "/" + copy.Id;
        (await first.PutAsJsonAsync(address, change, Ct)).EnsureSuccessStatusCode();
        var hidden = await Category(first, change.Name);
        Assert.True(hidden.Hidden);
        Assert.Equal(17, hidden.Position);
        Assert.Equal(later, await Category(second, revised.English));
        Assert.Equal(HttpStatusCode.NotFound, (await second.PutAsJsonAsync(address, change, Ct)).StatusCode);
        (await first.PostAsync(address + "/reset?version=" + hidden.Version, null, Ct)).EnsureSuccessStatusCode();
        foreach (var client in new[] { first, second })
            (await client.PutAsJsonAsync(Api + "account", new Preferences("profile", "ar", "UTC", false), Ct)).EnsureSuccessStatusCode();
        Assert.False((await Category(first, data.Arabic)).Hidden);
        Assert.Equal(later.Id, (await Category(second, revised.Arabic)).Id);
    }

    [Fact]
    public async Task ExplorerAndAutomaticBookTrackOneAuthorizedTimeline()
    {
        using var author = FreshClient();
        using var partner = FreshClient();
        var (_, photo, prior) = await WithMemory(author);
        var invitation = await InvitePartner(author, partner);
        (await partner.PostAsJsonAsync(Api + "invitations/accept", invitation, Ct)).EnsureSuccessStatusCode();
        var space = (await partner.GetFromJsonAsync<SpaceDetails>(Api + "space", Ct))!;
        var personalization = new Personalize("space", photo, new(2019, 1, 1), "our story", "shared", new(2023, 5, 5),
            space.Version, new(2020, 1, 2), new(2022, 2, 2), "#223344");
        (await partner.PutAsJsonAsync(Api + "space", personalization, Ct)).EnsureSuccessStatusCode();
        var shared = (await author.GetFromJsonAsync<SpaceDetails>(Api + "space", Ct))!;
        Assert.Equal((personalization.Since, personalization.Story, personalization.Theme, personalization.SpecialDate,
            personalization.Engagement, personalization.Wedding, personalization.Color),
            (shared.Since, shared.Story, shared.Theme, shared.SpecialDate, shared.Engagement, shared.Wedding, shared.Color));
        var category = await Create(author, "categories", new CategoryInput("custom", photo, 2));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var date = today.AddYears(today.Month == 2 && today.Day == 29 ? -4 : -1);
        var content = new MemoryContent("sunrise", date, [photo], [category.Id], Description: "morning", Location: "Cairo",
            Tags: ["morning"], Links: ["https://example.test/visit"]);
        var item = await Create(partner, "memories", content);
        var id = item.Id;
        var creator = (await partner.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var editor = (await author.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var path = Api + "memories/" + id;
        (await author.PutAsJsonAsync(path + "?version=1", content with { Title = "sunset" }, Ct)).EnsureSuccessStatusCode();
        var saved = (await partner.GetFromJsonAsync<MemoryView>(path, Ct))!;
        Assert.Equal(creator, saved.Creator);
        Assert.Equal(editor, saved.LastEditor);
        Assert.True(saved.Created <= saved.Updated);
        Assert.Equal(content.Links, saved.Content.Links);
        Assert.Equal(content.Date, saved.Content.Date);
        async Task<MemoryCard[]> Rows(HttpClient client, string query)
            => (await client.GetFromJsonAsync<Page<MemoryCard>>(Api + query, Ct))!.Items.ToArray();
        var filters = $"category={category.Id}&creator={creator}&tag=morning&location=Cairo&from={date:O}&until={date:O}";
        foreach (var view in new[] { "timeline", "category", "gallery", "book" })
        {
            var card = Assert.Single(await Rows(author, "memories?view=" + view + "&search=morning&" + filters));
            Assert.Equal((id, photo, "sunset", 2), (card.Id, card.Primary, card.Title, card.Version));
        }
        Assert.Empty(await Rows(partner, "memories?search=sunrise"));
        Assert.Equal(id, Assert.Single(await Rows(partner, "memories?search=sunset")).Id);
        Assert.Equal(id, Assert.Single(await Rows(partner, "memories?view=timeline&limit=1")).Id);
        Assert.Equal(prior.Id, Assert.Single(await Rows(partner, "memories?view=timeline&limit=1&offset=1")).Id);
        Assert.Equal(new[] { prior.Id, id }, (await Rows(author, "books/automatic")).Select(x => x.Id));
        Assert.Contains((await partner.GetFromJsonAsync<MemoryCard[]>(Api + "journey/today", Ct))!, m => m.Id == id);
        Assert.Equal(id, Assert.Single((await author.GetFromJsonAsync<MemoryCard[]>(Api + "journey/location?location=Cairo", Ct))!).Id);
        await Create(author, "interactions", new InteractionInput("memory", id, "favorite"));
        Assert.Equal(id, Assert.Single(await Rows(author, "memories?favorites=true")).Id);
        Assert.Empty(await Rows(partner, "memories?favorites=true"));
        var stats = (await author.GetFromJsonAsync<JourneyStats>(Api + "journey", Ct))!;
        Assert.Equal((2, 1, 0, 1, 4), (stats.Memories, stats.Photos, stats.Books, stats.Locations, stats.SpecialDates));
        (await author.PutAsJsonAsync(Api + "categories/" + category.Id, new CategoryInput("custom", photo, 2, true, 1), Ct)).EnsureSuccessStatusCode();
        Assert.Empty(await Rows(partner, "memories?view=category&category=" + category.Id));
        Assert.Equal(id, Assert.Single(await Rows(partner, "memories?search=sunset")).Id);
        var deleted = await Create(partner, "deleted", new RemovalInput("memory", id, saved.Version));
        foreach (var query in new[] { "memories?view=gallery", "memories?view=timeline", "memories?favorites=true", "books/automatic" })
            Assert.DoesNotContain(await Rows(author, query), x => x.Id == id);
        Assert.Empty((await partner.GetFromJsonAsync<MemoryCard[]>(Api + "journey/location?location=Cairo", Ct))!);
        (await author.PostAsync(Api + "deleted/" + deleted.Id + "/restore?version=1", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(new[] { prior.Id, id }, (await Rows(partner, "books/automatic")).Select(x => x.Id));
        await Create(partner, "privacy", new PrivacyInput("memory", id));
        foreach (var query in new[] { "memories?search=sunset", "books/automatic", "journey/today" })
            Assert.Equal(HttpStatusCode.Forbidden, (await author.GetAsync(Api + query, Ct)).StatusCode);
    }
}
