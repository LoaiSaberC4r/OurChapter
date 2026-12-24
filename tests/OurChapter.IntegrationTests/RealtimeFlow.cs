using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Api;
using OurChapter.Application.Accounts;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Persistence;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private sealed class LiveClient(WebSocket socket, CancellationToken ct) : IAsyncDisposable
    {
        private readonly Queue<JsonElement> frames = [];
        private int sequence;
        public static async Task<LiveClient> Connect(TestServer server, HttpClient client, CancellationToken ct)
        {
            var connector = server.CreateWebSocketClient();
            connector.ConfigureRequest = request => request.Headers.Authorization = client.DefaultRequestHeaders.Authorization!.ToString();
            var socket = await connector.ConnectAsync(new Uri("ws://localhost/api/v1/live"), ct);
            var live = new LiveClient(socket, ct);
            await live.Send(new { protocol = "json", version = 1 });
            Assert.Empty((await live.Receive()).EnumerateObject());
            return live;
        }
        private ValueTask Send(object payload) => socket.SendAsync(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload) + "\u001e").AsMemory(), WebSocketMessageType.Text, true, ct);
        private async Task<JsonElement> Receive()
        {
            var buffer = new byte[4096];
            while (frames.Count == 0)
            {
                var message = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                Assert.Equal(WebSocketMessageType.Text, message.MessageType);
                Assert.True(message.EndOfMessage);
                foreach (var json in Encoding.UTF8.GetString(buffer, 0, message.Count).Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
                {
                    var frame = JsonSerializer.Deserialize<JsonElement>(json);
                    if (frame.TryGetProperty("type", out var type) && type.GetInt32() == 6) continue;
                    frames.Enqueue(frame);
                }
            }
            return frames.Dequeue();
        }
        public async Task Watch() =>
            await Send(new { type = 4, invocationId = "unread", target = "WatchNotifications", arguments = Array.Empty<int>() });
        public async Task Unread(int expected)
        {
            var frame = await Receive();
            Assert.Equal(2, frame.GetProperty("type").GetInt32());
            Assert.Equal("unread", frame.GetProperty("invocationId").GetString());
            Assert.Equal(expected, frame.GetProperty("item").GetInt32());
        }
        public async Task Change(Guid id, string kind, int version)
        {
            var frame = await Receive();
            Assert.Equal("changed", frame.GetProperty("target").GetString());
            var arguments = frame.GetProperty("arguments");
            Assert.Equal(id, arguments[0].GetGuid());
            Assert.Equal(version, arguments[1].GetInt32());
            Assert.Equal(kind, arguments[2].GetString());
        }
        public async Task Join(Guid id, bool memory, int expectedPeople)
        {
            var invocationId = (++sequence).ToString();
            await Send(new { type = 1, invocationId, target = memory ? "SubscribeMemory" : "Subscribe", arguments = new[] { id } });
            if (expectedPeople > 0) await Change(id, "joined", 0);
            var completion = await Receive();
            Assert.Equal(3, completion.GetProperty("type").GetInt32());
            Assert.Equal(invocationId, completion.GetProperty("invocationId").GetString());
            if (expectedPeople > 0) Assert.Equal(expectedPeople, completion.GetProperty("result").GetInt32());
            else Assert.Contains("denied", completion.GetProperty("error").GetString());
        }
        public async ValueTask DisposeAsync()
        {
            if (socket.State == WebSocketState.Open) await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", ct);
            socket.Dispose();
        }
    }

    [Fact]
    public async Task LiveUnreadCountsFollowTheRecipientsInbox()
    {
        using var owner = FreshClient();
        var (_, _, memory) = await WithMemory(owner);
        var inbox = Api + "notifications";
        await ProcessJobs();
        (await owner.PostAsync(inbox + "/read-all", null, Ct)).EnsureSuccessStatusCode();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(50));
        await using var live = await LiveClient.Connect(app.Server, owner, timeout.Token);
        await live.Watch();
        await live.Unread(0);
        var export = await Create(owner, "exports", new Application.Publishing.OutputRequest(Guid.NewGuid(), "memory", memory.Id));
        await ProcessJobs();
        await live.Unread(1);
        var notices = (await owner.GetFromJsonAsync<Application.Journey.NoticeView[]>(inbox + "?unread=true", Ct))!;
        var notice = Assert.Single(notices);
        Assert.Equal("export", notice.Kind);
        var target = await owner.GetFromJsonAsync<Application.Journey.NoticeTarget>($"{inbox}/{notice.Id}/target", Ct);
        Assert.Equal(new Application.Journey.NoticeTarget("export", export.Id), target);
        (await owner.PostAsync($"{inbox}/{notice.Id}/read", null, Ct)).EnsureSuccessStatusCode();
        await live.Unread(0);
        (await owner.DeleteAsync($"{inbox}/{notice.Id}", Ct)).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await owner.GetFromJsonAsync<Application.Journey.NoticeView[]>(inbox, Ct))!, n => n.Id == notice.Id);
    }

    [Fact]
    public async Task SeparateHostsObserveCommittedMemoryVersions()
    {
        await using var firstHost = app.WithWebHostBuilder(_ => { });
        await using var secondHost = app.WithWebHostBuilder(_ => { });
        using var a = firstHost.CreateClient();
        using var b = secondHost.CreateClient();
        var (_, _, memory) = await WithMemory(a);
        var invitation = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invitation, Ct)).EnsureSuccessStatusCode();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        await using var first = await LiveClient.Connect(firstHost.Server, a, limit.Token);
        await using var second = await LiveClient.Connect(secondHost.Server, b, limit.Token);
        await first.Join(memory.Id, true, 1);
        await second.Join(memory.Id, true, 2);
        await first.Change(memory.Id, "joined", 0);
        var url = Api + "memories/" + memory.Id;
        var old = (await a.GetFromJsonAsync<MemoryView>(url, Ct))!;
        (await a.PutAsJsonAsync(url + "?version=1", old.Content with { Title = "remote" }, Ct)).EnsureSuccessStatusCode();
        await second.Change(memory.Id, "updated", 2);
        (await b.PostAsync(Api + "account/sessions/revoke-all", null, Ct)).EnsureSuccessStatusCode();
        await first.Change(memory.Id, "updated", 2);
        await first.Change(memory.Id, "left", 0);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await b.GetAsync(url, Ct)).StatusCode);
    }

    [Fact]
    public async Task LivePartnersSwitchResourcesAndResynchronizeAfterReconnect()
    {
        await using var host = app.WithWebHostBuilder(_ => { });
        using var a = host.CreateClient();
        using var b = host.CreateClient();
        var (_, _, memory) = await WithMemory(a);
        var token = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", token, Ct)).EnsureSuccessStatusCode();
        var book = await Create(a, "books/quick", new QuickBook(Guid.NewGuid(), "live", [memory.Id]));
        var url = Api + "books/" + book.Id;
        var design = (await b.GetFromJsonAsync<BookView>(url, Ct))!.Design;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        await using var first = await LiveClient.Connect(host.Server, a, limit.Token);
        await first.Join(memory.Id, true, 1);
        await using (var second = await LiveClient.Connect(host.Server, b, limit.Token))
        {
            await second.Join(memory.Id, true, 2);
            await first.Change(memory.Id, "joined", 0);
            var original = Api + "memories/" + memory.Id;
            var before = (await a.GetFromJsonAsync<MemoryView>(original, Ct))!;
            (await a.PutAsJsonAsync(original + "?version=1", before.Content with { Title = "edited" }, Ct)).EnsureSuccessStatusCode();
            await second.Change(memory.Id, "updated", 2);
            await first.Change(memory.Id, "updated", 2);
            Assert.Equal("edited", (await b.GetFromJsonAsync<MemoryView>(original, Ct))!.Content.Title);
            await second.Join(book.Id, false, 1);
            await first.Change(memory.Id, "left", 0);
            await first.Join(book.Id, false, 2);
            await second.Change(book.Id, "joined", 0);
        }
        await first.Change(book.Id, "left", 0);
        var edit = new BookEdit(Guid.NewGuid(), 1, design with { Title = "missed" });
        (await a.PutAsJsonAsync(url + "/canvas", edit, Ct)).EnsureSuccessStatusCode();
        await first.Change(book.Id, "save", 2);
        (await a.PutAsJsonAsync(url + "/canvas", edit, Ct)).EnsureSuccessStatusCode();
        await using var reconnected = await LiveClient.Connect(host.Server, b, limit.Token);
        await reconnected.Join(book.Id, false, 2);
        await first.Change(book.Id, "joined", 0);
        var history = await b.GetFromJsonAsync<RevisionInfo[]>(url + "/revisions?after=1", Ct);
        Assert.Equal(2, Assert.Single(history!).Number);
        Assert.Equal("missed", (await b.GetFromJsonAsync<BookView>(url, Ct))!.Design.Title);
        (await b.PostAsJsonAsync(url + "/finalize", new Transition(Guid.NewGuid(), 2), Ct)).EnsureSuccessStatusCode();
        await first.Change(book.Id, "finalize", 3);
    }

    [Theory]
    [InlineData("logout")]
    [InlineData("suspension")]
    [InlineData("removed")]
    [InlineData("privacy")]
    public async Task LiveUpdatesStopWhenAuthorityChanges(string action)
    {
        await using var host = app.WithWebHostBuilder(_ => { });
        using var a = host.CreateClient();
        using var b = host.CreateClient();
        var (space, _, memory) = await WithMemory(a);
        var invite = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();
        var user = (await b.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var client = await LiveClient.Connect(host.Server, b, timeout.Token);
        await client.Join(memory.Id, true, 1);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        switch (action)
        {
            case "logout":
                (await b.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
                break;
            case "suspension":
                Assert.Equal(1, await db.Users.Where(x => x.Id == user).ExecuteUpdateAsync(u => u.SetProperty(x => x.Suspended, true), Ct));
                break;
            case "removed":
                Assert.Equal(1, await db.Members.Where(x => x.UserId == user && x.SpaceId == space).ExecuteDeleteAsync(Ct));
                break;
            case "privacy":
                await Create(a, "privacy", new PrivacyInput("memory", memory.Id));
                break;
        }
        // Simulate a delayed change committed before the restriction. The next frame must be the denied invocation.
        await scope.ServiceProvider.GetRequiredService<LiveChanges>().Publish(new(space, memory.Id, 1, "updated"), Ct);
        Assert.Empty(scope.ServiceProvider.GetRequiredService<Presence>().Active);
        await client.Join(memory.Id, true, 0);
    }
}
