using System.Net;
using System.Net.Http.Json;
using System.IO.Compression;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Library;
using OurChapter.Application.Books;
using OurChapter.Application.Journey;
using OurChapter.Application.Governance;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Persistence;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private const string Api = "/api/v1/";
    private async Task<Guid> UploadPhoto(HttpClient client)
    {
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAACXBIWXMAAAABAAAAAQBPJcTWAAAAIUlEQVR4nGP8y0AaYCFRPcOoBmIAC1GqkMCoBmIAyaEEAGgAATusqEGCAAAAAElFTkSuQmCC");
        var response = await client.PostAsJsonAsync(Api + "media/uploads", new[] { new Upload("staged", "image/png", bytes.Length) }, Ct);
        var asset = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!.Single();
        var url = Api + "media/uploads/" + asset.Id;
        foreach (var offset in new[] { 0, 0, 40 })
        {
            using var payload = new ByteArrayContent(offset == 0 ? bytes[..40] : bytes[40..]);
            (await client.PutAsync(url + "?offset=" + offset, payload, Ct)).EnsureSuccessStatusCode();
        }
        await ProcessJobs();
        Assert.Equal("ready", (await client.GetFromJsonAsync<UploadState>(url, Ct))!.State);
        return asset.Id;
    }
    private async Task ProcessJobs()
    {
        for (var i = 0; i < 80; i++)
        {
            using var scope = app.Services.CreateScope();
            if (!await scope.ServiceProvider.GetRequiredService<JobPump>().Once(Ct)) return;
        }
    }
    private static async Task<Receipt> Create(HttpClient client, string path, object data)
    {
        var response = await client.PostAsJsonAsync(Api + path, data, Ct);
        if (!response.IsSuccessStatusCode) Assert.Fail(path + " " + await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<Receipt>(Ct))!;
    }
    [Fact]
    public async Task PrivateLibraryWorkflow()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null,
            "Opt in with OC_BROWSER and installed FFmpeg");
        var (alice, _) = await SignedIn(Address());
        var email = Address();
        var (bob, _) = await SignedIn(email);
        var (third, _) = await SignedIn(Address());
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            var admin = (await third.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
            db.UserClaims.Add(new Microsoft.AspNetCore.Identity.IdentityUserClaim<Guid> { UserId = admin.Id, ClaimType = "permission", ClaimValue = "catalog.manage" });
            await db.SaveChangesAsync(Ct);
        }
        await Create(third, "admin/catalog", new CatalogInput("category", "Test", "اختبار"));
        // Reproduce overlapping translations even in a fresh, single-test database.
        await Create(third, "admin/catalog", new CatalogInput("category", "test", "اختبار"));
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync(Api + "admin/catalog", Ct)).StatusCode);
        var photo = await UploadPhoto(alice);
        var start = new Personalize("Test", photo, new(2025, 5, 5));
        var created = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => alice.PostAsJsonAsync(Api + "space", start, Ct)));
        Assert.Single(created, x => x.IsSuccessStatusCode);
        Assert.Single(created, x => x.StatusCode == HttpStatusCode.Conflict);
        await Create(alice, "invitations", new Invite(email));
        var old = new Answer((await app.LastMessage(email)).Split(' ').Last());
        (await alice.PostAsync(Api + "invitations/resend", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsJsonAsync(Api + "invitations/accept", old, Ct)).StatusCode);
        var proof = new Answer((await app.LastMessage(email)).Split(' ').Last());
        Assert.False((await third.PostAsJsonAsync(Api + "invitations/accept", proof, Ct)).IsSuccessStatusCode);
        var join = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => bob.PostAsJsonAsync(Api + "invitations/accept", proof, Ct)));
        Assert.Single(join, r => r.IsSuccessStatusCode);
        var current = (await bob.GetFromJsonAsync<SpaceDetails>(Api + "space", Ct))!;
        var personalization = start with { Version = current.Version, Since = null, Color = "#339999", Wedding = new(2024, 2, 29) };
        var edits = await Task.WhenAll(alice.PutAsJsonAsync(Api + "space", personalization, Ct), bob.PutAsJsonAsync(Api + "space", personalization, Ct));
        Assert.Single(edits, x => x.IsSuccessStatusCode);
        Assert.Single(edits, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Null((await alice.GetFromJsonAsync<SpaceDetails>(Api + "space", Ct))!.Since);
        var other = await UploadPhoto(third);
        await Create(third, "space", start with { Photo = other });
        Assert.Equal(HttpStatusCode.NotFound, (await third.GetAsync(Api + "media/" + photo, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await third.GetAsync(Api + "admin/stats", Ct)).StatusCode);
        (await bob.GetAsync(Api + "media/" + photo + "?preview=true", Ct)).EnsureSuccessStatusCode();
        var category = (await bob.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.First().Id;
        await CheckCategories(alice, bob, photo);
        var content = new MemoryContent("ذكرى", new DateOnly(2026, 4, 1), [photo], [category]);
        Assert.False((await alice.PostAsJsonAsync(Api + "memories", content with { Photos = [other] }, Ct)).IsSuccessStatusCode);
        var memory = await Create(bob, "memories", content);
        Assert.Equal(HttpStatusCode.NotFound, (await third.GetAsync(Api + "memories/" + memory.Id, Ct)).StatusCode);
        var view = await alice.GetFromJsonAsync<MemoryView>(Api + "memories/" + memory.Id, Ct);
        Assert.Equal(photo, view!.Content.Primary);
        var quick = new QuickBook(Guid.NewGuid(), "book", [memory.Id]);
        var book = await Create(alice, "books/quick", quick);
        Assert.Equal(book, await Create(alice, "books/quick", quick));
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsJsonAsync(Api + "books/quick", quick with { Title = "changed" }, Ct)).StatusCode);
        using (var auditScope = app.Services.CreateScope())
        {
            var db = auditScope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            var denied = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
                db.Database.ExecuteSqlInterpolatedAsync($"UPDATE memories.Memories SET [Primary]={other} WHERE Id={memory.Id}", Ct));
            Assert.Equal(547, denied.Number);
            await tx.RollbackAsync(Ct);
        }
        await CheckSubscription(third, memory.Id, false, "SubscribeMemory");
        await CheckSubscription(alice, memory.Id, true, "SubscribeMemory");
        await CheckSubscription(third, book.Id, allowed: false);
        await CheckSubscription(bob, book.Id, allowed: true);
        var path = "books/" + book.Id;
        var design = (await bob.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design;
        var pageUrl = Api + path + "/pages/" + design.Pages[0].Id;
        Assert.Equal(HttpStatusCode.NotFound, (await third.GetAsync(pageUrl, Ct)).StatusCode);
        Assert.Equal(design.Pages[0].Id, (await alice.GetFromJsonAsync<Canvas>(pageUrl, Ct))!.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(Api + path + "/pages/" + Guid.NewGuid(), Ct)).StatusCode);
        var race = await Task.WhenAll(alice.PutAsJsonAsync(Api + path + "/canvas", new BookEdit(Guid.NewGuid(), 1, design), Ct),
            bob.PostAsJsonAsync(Api + path + "/finalize", new Transition(Guid.NewGuid(), 1), Ct));
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Single(race, r => r.IsSuccessStatusCode);
        var qr = await Create(alice, "qr", new ReferenceRequest(book.Id, "book"));
        Assert.Equal(HttpStatusCode.NotFound, (await third.GetAsync(Api + "qr/" + qr.Id, Ct)).StatusCode);
        (await bob.GetAsync(Api + "qr/" + qr.Id + "/image", Ct)).EnsureSuccessStatusCode();
        var comment = await Create(alice, "interactions", new InteractionInput("memory", memory.Id, "comment", "ذكرى"));
        await Create(bob, "interactions", new InteractionInput("memory", memory.Id, "comment", "reply", comment.Id));
        await Create(bob, "interactions", new InteractionInput("memory", memory.Id, "favorite"));
        var comments = await alice.GetFromJsonAsync<InteractionView[]>(Api + "interactions?resource=memory&target=" + memory.Id, Ct);
        Assert.Equal(2, comments!.Length);
        Assert.DoesNotContain(comments, x => x.Kind == "favorite");
        var recipient = (await bob.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var capsule = await Create(alice, "capsules", new DraftCapsule("time", null, recipient, DateTimeOffset.UtcNow.AddDays(2), new("sealed", [], [], [])));
        (await alice.PostAsync(Api + "capsules/" + capsule.Id + "/seal?version=1", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync(Api + "capsules/" + capsule.Id + "/contents", Ct)).StatusCode);
        var pdf = await Create(bob, "exports", new OutputRequest(Guid.NewGuid(), "pdf", book.Id));
        var archive = await Create(bob, "exports", new OutputRequest(Guid.NewGuid(), "world"));
        await ProcessJobs();
        Assert.NotEmpty((await bob.GetFromJsonAsync<NoticeView[]>(Api + "notifications", Ct))!);
        var download = Api + "exports/" + pdf.Id + "/download";
        Assert.Equal(HttpStatusCode.NotFound, (await third.GetAsync(download, Ct)).StatusCode);
        Assert.True((await bob.GetByteArrayAsync(download, Ct)).AsSpan().StartsWith("%PDF-"u8));
        using var zip = new ZipArchive(new MemoryStream(await bob.GetByteArrayAsync(Api + "exports/" + archive.Id + "/download", Ct)));
        Assert.Single(zip.Entries, x => x.FullName.StartsWith("originals/"));
        Assert.DoesNotContain(zip.Entries, x => x.FullName.Contains("capsule"));
        await StudioWorkflow(alice, bob, photo, category, qr.Id);
        await BothRecipients(alice, bob, recipient);
        await DependencyWorkflow(alice, bob, memory.Id, category);
        var deletion = await Create(alice, "deleted", new RemovalInput("memory", memory.Id, 1));
        var request = Api + "deleted/" + deletion.Id;
        (await alice.PostAsync(request + "/request?version=1", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PostAsync(request + "/approve?version=2", null, Ct)).StatusCode);
        (await bob.PostAsync(request + "/reject?version=2", null, Ct)).EnsureSuccessStatusCode();
        (await bob.PostAsync(request + "/restore?version=3", null, Ct)).EnsureSuccessStatusCode();
        (await alice.GetAsync(Api + "memories/" + memory.Id, Ct)).EnsureSuccessStatusCode();
        var held = await Create(alice, "deleted", new RemovalInput("memory", memory.Id, 3));
        var heldUrl = Api + "deleted/" + held.Id;
        (await alice.PostAsync(heldUrl + "/request?version=1", null, Ct)).EnsureSuccessStatusCode();
        (await bob.PostAsync(heldUrl + "/approve?version=2", null, Ct)).EnsureSuccessStatusCode();
        var queued = await Create(bob, "exports", new OutputRequest(Guid.NewGuid(), "world"));
        await Create(alice, "privacy", new PrivacyInput("book", book.Id));
        await ProcessJobs();
        using (var check = app.Services.CreateScope())
        {
            var db = check.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            Assert.True(await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(m => m.Id == memory.Id && m.Deleted != null, Ct));
            Assert.True(await db.Publications.AnyAsync(p => p.Id == queued.Id && p.State == "revoked", Ct));
            Assert.False(File.Exists(Path.Combine(app.Root, queued.Id.ToString("N") + ".zip")));
        }
        Assert.False((await bob.GetAsync(pageUrl, Ct)).IsSuccessStatusCode);
        Assert.False((await bob.GetAsync(Api + path + "/revisions/1", Ct)).IsSuccessStatusCode);
        Assert.False((await bob.GetAsync(download, Ct)).IsSuccessStatusCode);
        Assert.False((await bob.GetAsync(Api + "media/" + photo, Ct)).IsSuccessStatusCode);
    }

    private async Task CheckSubscription(HttpClient client, Guid book, bool allowed, string method = "Subscribe")
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        var connector = app.Server.CreateWebSocketClient();
        connector.ConfigureRequest = request =>
            request.Headers.Authorization = client.DefaultRequestHeaders.Authorization!.ToString();
        using var socket = await connector.ConnectAsync(new Uri("ws://localhost/api/v1/live"), token);
        async Task Send(object payload)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(payload) + "\u001e";
            await socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(json).AsMemory(),
                System.Net.WebSockets.WebSocketMessageType.Text, true, token);
        }
        var buffer = new byte[4096];
        async Task<string> Receive()
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), token);
            Assert.True(result.EndOfMessage);
            return System.Text.Encoding.UTF8.GetString(buffer, 0, result.Count);
        }
        await Send(new { protocol = "json", version = 1 });
        Assert.StartsWith("{}", await Receive());
        await Send(new { type = 1, invocationId = "1", target = method, arguments = new[] { book } });
        var result = await Receive();
        while (!result.Contains("\"type\":3", StringComparison.Ordinal)) result += await Receive();
        if (allowed)
        {
            Assert.Contains("joined", result);
            Assert.DoesNotContain("error", result);
        }
        else
        {
            Assert.Contains("denied", result);
            Assert.DoesNotContain("joined", result);
        }
        await socket.CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "", token);
    }

    [Fact]
    public async Task RealtimeRequiresAuthentication()
    {
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(Api + "live/negotiate?negotiateVersion=1", null, Ct)).StatusCode);
    }
}
