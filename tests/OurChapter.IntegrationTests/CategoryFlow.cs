using System.Net;
using System.Net.Http.Json;
using OurChapter.Application;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Domain;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private static async Task CheckCategories(HttpClient alice, HttpClient bob, Guid photo)
    {
        var defaults = (await alice.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.Where(x => x.IsDefault).ToList();
        Assert.Single(defaults, x => SearchText.Key(x.Name) == SearchText.Key("Test"));
        var original = defaults.First();
        Assert.NotEmpty(await alice.GetByteArrayAsync(original.Representative, Ct));
        var url = Api + "categories/" + original.Id;
        var change = new CategoryInput("New", photo, 3, true, original.Version, "star", "#445566", "custom");
        (await bob.PutAsJsonAsync(url, change, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync(url + "/reset?version=" + original.Version, null, Ct)).StatusCode);
        (await alice.PostAsync(url + "/reset?version=" + (original.Version + 1), null, Ct)).EnsureSuccessStatusCode();
        var reset = (await alice.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.Single(x => x.Id == original.Id);
        Assert.Equal(original with { Version = reset.Version }, reset);
        Assert.Equal(original.Version + 2, reset.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await bob.PostAsJsonAsync(Api + "categories", new CategoryInput("  TEST ", null, 1), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await bob.PostAsJsonAsync(Api + "categories", new CategoryInput("اختبار", null, 1), Ct)).StatusCode);
        var custom = await Create(bob, "categories", new CategoryInput("private", photo, 2));
        var content = new MemoryContent("Trip", new(2020, 2, 29), [photo], [custom.Id], Tags: ["city"]);
        var memory = await Create(bob, "memories", content);
        var deletion = new RemovalInput("category", custom.Id, 1);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsJsonAsync(Api + "deleted", deletion, Ct)).StatusCode);
        var removed = await Create(alice, "deleted", deletion with { Replacement = original.Id });
        var view = (await bob.GetFromJsonAsync<MemoryView>(Api + "memories/" + memory.Id, Ct))!;
        Assert.Equal(original.Id, Assert.Single(view.Content.Categories));
        Assert.NotNull(view.Creator);
        Assert.NotEqual(view.Creator, view.LastEditor);
        var result = await alice.GetFromJsonAsync<Page<MemoryCard>>(Api + "memories?view=category&sort=oldest&tag=city&category=" + original.Id + "&creator=" + view.Creator, Ct);
        Assert.Equal(memory.Id, Assert.Single(result!.Items).Id);
        (await bob.PostAsync(Api + "deleted/" + removed.Id + "/restore?version=1", null, Ct)).EnsureSuccessStatusCode();
        var race = await Task.WhenAll(bob.PutAsJsonAsync(Api + "memories/" + memory.Id + "?version=" + view.Version, content, Ct),
            alice.PostAsJsonAsync(Api + "deleted", deletion with { Version = 3 }, Ct));
        Assert.Single(race, x => x.IsSuccessStatusCode);
        Assert.DoesNotContain(race, x => x.StatusCode == HttpStatusCode.InternalServerError);
    }
}
