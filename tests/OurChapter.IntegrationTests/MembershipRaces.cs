using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private async Task<Answer> InvitePartner(HttpClient owner, HttpClient partner)
    {
        var email = Address();
        await SignedIn(email, partner);
        await Create(owner, "invitations", new Invite(email));
        return new Answer((await app.LastMessage(email)).Split(' ').Last());
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("resend")]
    [InlineData("expire")]
    [InlineData("erase-owner")]
    [InlineData("erase-invitee")]
    public async Task InvitationRacesKeepMembershipConsistent(string action)
    {
        using var a = FreshClient();
        using var b = FreshClient();
        var (space, _, memory) = await WithMemory(a);
        var token = await InvitePartner(a, b);
        var invitee = (await b.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var invitations = db.Invitations.Where(x => x.SpaceId == space);
        var current = await invitations.AsNoTracking().SingleAsync(Ct);
        Assert.InRange((current.Until - DateTimeOffset.UtcNow).TotalMinutes, 4318, 4321);
        var url = Api + "invitations";
        Task<HttpResponseMessage> Accept() => b.PostAsJsonAsync(url + "/accept", token, Ct);
        if (action == "expire")
        {
            await invitations.ExecuteUpdateAsync(u => u.SetProperty(i => i.Until, DateTimeOffset.UtcNow), Ct);
            Assert.Equal(HttpStatusCode.Forbidden, (await Accept()).StatusCode);
        }
        var deleting = action.StartsWith("erase-", StringComparison.Ordinal);
        var erasing = action == "erase-owner" ? a : b;
        Task<HttpResponseMessage> Compete() => action switch
        {
            "cancel" => a.DeleteAsync(url, Ct),
            "resend" or "expire" => a.PostAsync(url + "/resend", null, Ct),
            _ => erasing.PostAsJsonAsync(Api + "account/delete", new Credentials(password), Ct)
        };
        var pair = await Task.WhenAll(Accept(), Compete());
        Assert.All(pair, response => Assert.True(response.IsSuccessStatusCode || response.StatusCode is
            HttpStatusCode.Conflict or HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized,
            response.StatusCode.ToString()));
        if (deleting)
        {
            if (!pair[1].IsSuccessStatusCode)
            {
                Assert.Equal(HttpStatusCode.Conflict, pair[1].StatusCode);
                (await Compete()).EnsureSuccessStatusCode();
            }
            Assert.Equal(HttpStatusCode.Unauthorized, (await erasing.GetAsync(Api + "account", Ct)).StatusCode);
        }
        else Assert.Single(pair, response => response.IsSuccessStatusCode);

        var accepted = pair[0].IsSuccessStatusCode;
        var stored = await db.Spaces.SingleAsync(s => s.Id == space, Ct);
        Assert.Equal(accepted, stored.Active);
        Assert.Equal(deleting && (accepted || action == "erase-owner"), stored.Restricted);
        Assert.Equal(accepted ? 2 : 1, await db.Members.CountAsync(m => m.SpaceId == space, Ct));
        Assert.Equal(accepted, await db.Members.AnyAsync(m => m.UserId == invitee.Id && m.SpaceId == space, Ct));
        Assert.Equal(accepted, await invitations.AnyAsync(i => i.Id == current.Id && i.State == "accepted", Ct));
        Assert.Equal(accepted ? 1 : 0, await db.Notices.CountAsync(n => n.Source == current.Id && n.Kind == "joined", Ct));
        Assert.False((await Accept()).IsSuccessStatusCode);
        Assert.True(await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(m => m.Id == memory.Id && m.Deleted == null, Ct));
        if (stored.Restricted)
            Assert.False((await (erasing == a ? b : a).GetAsync(Api + "memories/" + memory.Id, Ct)).IsSuccessStatusCode);
        if (!deleting)
        {
            var replaced = !accepted && action != "cancel";
            Assert.Equal(replaced ? 1 : 0, await invitations.CountAsync(i => i.State == "pending", Ct));
            if (replaced)
            {
                var next = new Answer((await app.LastMessage(invitee.Email)).Split(' ').Last());
                Assert.NotEqual(token, next);
                (await b.PostAsJsonAsync(url + "/accept", next, Ct)).EnsureSuccessStatusCode();
            }
        }
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("update")]
    [InlineData("approve")]
    public async Task PartnerWritesAgreeOnFinalVersion(string action)
    {
        using var a = FreshClient();
        using var b = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        var token = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", token, Ct)).EnsureSuccessStatusCode();
        var url = Api + "memories/" + memory.Id;
        var before = (await a.GetFromJsonAsync<MemoryView>(url, Ct))!;
        var edit = url + "?version=" + before.Version;
        var delete = new RemovalInput("memory", memory.Id, before.Version);
        if (action == "approve")
        {
            var row = await Create(a, "deleted", delete);
            var path = Api + "deleted/" + row.Id + "/";
            (await a.PostAsync(path + "request?version=1", null, Ct)).EnsureSuccessStatusCode();
            var result = await Task.WhenAll(a.PostAsync(path + "restore?version=2", null, Ct),
                b.PostAsync(path + "approve?version=2", null, Ct));
            Assert.Single(result, r => r.IsSuccessStatusCode);
            Assert.Single(result, r => r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict);
            await ProcessJobs();
            Assert.Equal(result[0].IsSuccessStatusCode, (await b.GetAsync(url, Ct)).IsSuccessStatusCode);
            return;
        }
        var response = await Task.WhenAll(a.PutAsJsonAsync(edit, before.Content with { Title = "first" }, Ct),
            action == "delete" ? b.PostAsJsonAsync(Api + "deleted", delete, Ct) :
                b.PutAsJsonAsync(edit, before.Content with { Title = "second" }, Ct));
        Assert.Single(response, r => r.IsSuccessStatusCode);
        Assert.Single(response, r => r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict);
        if (action == "delete" && response[1].IsSuccessStatusCode)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(url, Ct)).StatusCode);
            var rows = await b.GetFromJsonAsync<DeletedItem[]>(Api + "deleted", Ct);
            var request = Assert.Single(rows!);
            (await b.PostAsync(Api + "deleted/" + request.Id + "/restore?version=1", null, Ct)).EnsureSuccessStatusCode();
            Assert.Equal(before.Content.Title, (await b.GetFromJsonAsync<MemoryView>(url, Ct))!.Content.Title);
        }
        else
        {
            var saved = (await b.GetFromJsonAsync<MemoryView>(url, Ct))!;
            Assert.Equal(before.Version + 1, saved.Version);
            Assert.Equal(response[0].IsSuccessStatusCode ? "first" : "second", saved.Content.Title);
            Assert.Equal(saved.Content.Title, (await a.GetFromJsonAsync<MemoryView>(url, Ct))!.Content.Title);
        }
    }
}
