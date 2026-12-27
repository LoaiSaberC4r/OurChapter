using System.Net;
using System.Net.Http.Json;
using OurChapter.Application;
using OurChapter.Application.Journey;
using OurChapter.Application.Accounts;
using OurChapter.Application.Library;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task PrivateExplorerAndExactCoordinates()
    {
        using var a = FreshClient();
        using var b = FreshClient();
        using var outsider = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        await WithMemory(outsider);
        var invite = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();
        var filter = new Explore("Private", Location: "City", Offset: 48, View: "timeline", Sort: "oldest");
        var saved = await Create(a, "memories/filters", filter);
        var path = Api + "memories/filters/" + saved.Id;
        Assert.Equal(filter, await a.GetFromJsonAsync<Explore>(path, Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path, Ct)).StatusCode);
        var detail = (await a.GetFromJsonAsync<MemoryView>(Api + "memories/" + memory.Id, Ct))!;
        var data = detail.Content with { Latitude = 30, Longitude = 31, Location = null };
        var first = await Create(a, "memories", data with { Title = "Unnamed" });
        var named = await Create(a, "memories", data with { Title = "Named", Location = "City" });
        await Create(a, "memories", data with { Title = "Nearby", Latitude = 30.0000001 });
        var pins = await b.GetFromJsonAsync<Place[]>(Api + "journey/places?pins=true", Ct);
        Assert.Equal(2, Assert.Single(pins!, p => p.Latitude == 30).Count);
        async Task<PinPage> PageFor(HttpClient client, int offset) =>
            (await (await client.PostAsJsonAsync(Api + "journey/pin", new PinSearch(first.Id, Offset: offset), Ct))
                .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<PinPage>(Ct))!;
        Assert.Equal(2, (await PageFor(b, 0)).Items.Count);
        Assert.Single((await PageFor(b, 1)).Items);
        Assert.Empty((await PageFor(outsider, 0)).Items);
        await Create(a, "memories/bulk-operations", new BulkRequest(Guid.NewGuid(), "softDelete", [new(named.Id, 1)]));
        await ProcessJobs();
        var remaining = await PageFor(b, 0);
        Assert.Equal(1, remaining.Total);
        Assert.Equal(first.Id, Assert.Single(remaining.Items).Id);

        using var refreshed = FreshClient();
        var profile = (await a.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        var response = await refreshed.PostAsJsonAsync(Api + "auth/login", new Login(profile.Email, password), Ct);
        var credentials = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AuthPair>(Ct))!;
        refreshed.DefaultRequestHeaders.Authorization = new("Bearer", credentials.AccessToken);
        Assert.Equal(filter, await refreshed.GetFromJsonAsync<Explore>(path, Ct));
        (await refreshed.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(path, Ct)).StatusCode);
        (await a.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync(path, Ct)).StatusCode);
    }

    [Fact]
    public async Task MemoryCollaboration()
    {
        using var a = FreshClient();
        using var b = FreshClient();
        using var outsider = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        await WithMemory(outsider);
        var invite = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();
        var url = Api + "memories/" + memory.Id;
        var detail = (await a.GetFromJsonAsync<MemoryView>(url, Ct))!;
        var content = detail.Content with { Latitude = 30, Longitude = 31, Location = "City" };
        var edit = url + "?version=" + detail.Version;
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync(edit, content with { Latitude = 91 }, Ct)).StatusCode);
        (await a.PutAsJsonAsync(edit, content, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(30, Assert.Single((await b.GetFromJsonAsync<Place[]>(Api + "journey/places?pins=true", Ct))!).Latitude);
        var favorite = new InteractionInput("memory", memory.Id, "favorite");
        var mine = await Create(a, "interactions", favorite);
        Assert.Equal(mine.Id, (await Create(a, "interactions", favorite)).Id);
        var shared = await Create(b, "interactions", favorite with { Kind = "shared-favorite" });
        var comment = favorite with { Kind = "comment", Body = "First" };
        var root = await Create(a, "interactions", comment);
        var endpoint = Api + "interactions/" + root.Id;
        var change = new CommentEdit(1, "Changed");
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync(endpoint, change, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PutAsJsonAsync(endpoint, change, Ct)).StatusCode);
        (await a.PutAsJsonAsync(endpoint, change, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await a.PutAsJsonAsync(endpoint, change, Ct)).StatusCode);
        var reply = await Create(b, "interactions", comment with { Parent = root.Id, Body = "Reply" });
        (await a.DeleteAsync(endpoint + "?version=2", Ct)).EnsureSuccessStatusCode();
        var rows = (await b.GetFromJsonAsync<InteractionView[]>(Api + "interactions?resource=memory&target=" + memory.Id, Ct))!;
        Assert.Null(Assert.Single(rows, x => x.Id == root.Id).Body);
        Assert.Equal(root.Id, Assert.Single(rows, x => x.Id == reply.Id).Parent);
        var reaction = favorite with { Kind = "reaction", Body = "👍" };
        var first = await Create(a, "interactions", reaction);
        var second = await Create(a, "interactions", reaction with { Version = 1, Body = "👏" });
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync(Api + "interactions", reaction with { Version = 1 }, Ct)).StatusCode);
        var cards = (await b.GetFromJsonAsync<Page<MemoryCard>>(Api + "books/automatic", Ct))!;
        var summary = Assert.Single(cards.Items).Social!;
        Assert.Null(summary.Personal);
        Assert.Equal(shared.Id, summary.Shared);
        Assert.Equal(1, summary.Comments);
        Assert.Equal(1, summary.Reactions["👏"]);
        Assert.Equal(mine.Id, (await a.GetFromJsonAsync<MemoryView>(url, Ct))!.Social!.Personal);
        (await a.DeleteAsync(Api + "interactions/" + second.Id + "?version=2", Ct)).EnsureSuccessStatusCode();
        Assert.Empty((await b.GetFromJsonAsync<MemoryView>(url, Ct))!.Social!.Reactions);
    }
}
