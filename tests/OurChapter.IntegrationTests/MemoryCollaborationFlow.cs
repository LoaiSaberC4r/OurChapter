using System.Net;
using System.Net.Http.Json;
using OurChapter.Application;
using OurChapter.Application.Journey;
using OurChapter.Application.Library;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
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
