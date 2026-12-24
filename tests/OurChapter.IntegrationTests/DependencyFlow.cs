using OurChapter.Application;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using System.Net;
using System.Net.Http.Json;
using System.IO.Compression;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private async Task DependencyWorkflow(HttpClient alice, HttpClient bob, Guid memory, Guid category)
    {
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAIAAAAlC+aJAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAfUlEQVR4nNXOQQkAMAzAwAziX3KZiD5KTsE9GMokTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuK8Dmx9AL4B/CSASMgAAAAASUVORK5CYII=");
        async Task<UploadState> UploadShared()
        {
            var url = Api + "media/uploads";
            var response = await alice.PostAsJsonAsync(url, new[] { new Upload("shared", "image/png", bytes.Length) }, Ct);
            var row = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!.Single();
            url += "/" + row.Id;
            async Task<HttpResponseMessage> Complete()
            {
                using var body = new ByteArrayContent(bytes);
                return await alice.PutAsync(url + "?offset=0", body, Ct);
            }
            var attempts = await Task.WhenAll(Complete(), Complete());
            Assert.Contains(attempts, a => a.IsSuccessStatusCode);
            Assert.All(attempts, a => Assert.True(a.IsSuccessStatusCode || a.StatusCode == HttpStatusCode.Conflict));
            await ProcessJobs();
            return (await alice.GetFromJsonAsync<UploadState>(url, Ct))!;
        }
        var asset = await UploadShared();
        Assert.Equal("ready", asset.State);
        var duplicate = await UploadShared();
        Assert.Equal(asset.Id, duplicate.DuplicateOf);
        var art = await Create(bob, "categories", new CategoryInput("Reuse", asset.Id, 8));
        var page = new Canvas(Guid.NewGuid(), 500, 500, [new(Guid.NewGuid(), "photo", 50, 20, 400, 300, 1, Media: asset.Id)]);
        var book = await Create(alice, "books", new NewBook(Guid.NewGuid(), new Design("Preserve", [page])));
        var media = Api + "media/" + asset.Id;
        var references = (await bob.GetFromJsonAsync<Dependencies>(media + "/dependencies", Ct))!;
        Assert.Contains(book.Id, references.Books);
        Assert.Contains(art.Id, references.Categories);
        var qr = await Create(alice, "qr", new ReferenceRequest(asset.Id, "media", 6, "#123456"));
        var row = await Create(bob, "deleted", new RemovalInput("media", asset.Id, asset.Version));
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(Api + "qr/" + qr.Id, Ct)).StatusCode);
        var revision = Api + "books/" + book.Id + "/revisions/1";
        Assert.Equal("placeholder", (await alice.GetFromJsonAsync<Design>(revision, Ct))!.Pages[0].Elements[0].Kind);
        (await alice.PostAsync(Api + $"deleted/{row.Id}/restore?version=1", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(asset.Id, (await bob.GetFromJsonAsync<Design>(revision, Ct))!.Pages[0].Elements[0].Media);
        Assert.Equal(bytes, await bob.GetByteArrayAsync(media + "?original=true", Ct));
        (await bob.GetAsync(Api + "qr/" + qr.Id, Ct)).EnsureSuccessStatusCode();
        var restored = await alice.GetFromJsonAsync<UploadState>(Api + "media/uploads/" + asset.Id, Ct);
        row = await Create(bob, "deleted", new RemovalInput("media", asset.Id, restored!.Version));
        var request = Api + "deleted/" + row.Id;
        (await alice.PostAsync(request + "/request?version=1", null, Ct)).EnsureSuccessStatusCode();
        (await bob.PostAsync(request + "/approve?version=2", null, Ct)).EnsureSuccessStatusCode();
        await ProcessJobs();
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(media, Ct)).StatusCode);
        var history = (await alice.GetFromJsonAsync<Design>(Api + "books/" + book.Id + "/revisions/1", Ct))!;
        Assert.Equal("placeholder", Assert.Single(history.Pages[0].Elements).Kind);
        var visible = await alice.GetFromJsonAsync<Canvas>(Api + "books/" + book.Id + "/pages/" + page.Id, Ct);
        Assert.Equal("placeholder", Assert.Single(visible!.Elements).Kind);
        var fallback = (await bob.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.Single(c => c.Id == art.Id);
        Assert.Null(fallback.Image);
        Assert.NotEmpty(await bob.GetByteArrayAsync(fallback.Representative, Ct));
        var activities = (await alice.GetFromJsonAsync<AuditView[]>(Api + "activity", Ct))!;
        Assert.Contains(activities, a => a.Target == memory && a.Action == "memory.created");
        var historyExport = await Create(alice, "activities/export?operation=" + Guid.NewGuid(), new { });
        await ProcessJobs();
        using (var archive = new ZipArchive(new MemoryStream(await alice.GetByteArrayAsync(Api + $"exports/{historyExport.Id}/download", Ct))))
        {
            Assert.Equal(2, archive.Entries.Count);
            await using var stream = await archive.GetEntry("activities.json")!.OpenAsync(Ct);
            using var data = await System.Text.Json.JsonDocument.ParseAsync(stream, cancellationToken: Ct);
            var events = data.RootElement.EnumerateArray().ToArray();
            Assert.Contains(events, entry => entry.GetProperty("Target").GetGuid() == memory);
            Assert.All(events, entry => Assert.All(entry.EnumerateObject(), field =>
                Assert.Contains(field.Name, new[] { "Id", "Target", "UserId", "ResourceType", "Code", "ResourceVersion", "Fields", "At" })));
        }
        foreach (var (kind, id) in new (string, Guid?)[] { ("personal", null), ("memory", memory), ("category", category) })
        {
            var export = await Create(alice, "exports", new OutputRequest(Guid.NewGuid(), kind, id));
            await ProcessJobs();
            using var archive = new ZipArchive(new MemoryStream(await alice.GetByteArrayAsync(Api + "exports/" + export.Id + "/download", Ct)));
            Assert.NotNull(archive.GetEntry("manifest.json"));
            if (kind == "personal") Assert.NotNull(archive.GetEntry("profile.json"));
            else Assert.NotNull(archive.GetEntry("memories/" + memory + ".json"));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.Contains("capsule") || e.FullName.Contains(asset.Id.ToString()));
        }
        var inbox = Api + "notifications";
        var notice = (await bob.GetFromJsonAsync<OurChapter.Application.Journey.NoticeView[]>(inbox, Ct))!.First();
        (await bob.PostAsync($"{inbox}/{notice.Id}/read", null, Ct)).EnsureSuccessStatusCode();
        (await bob.DeleteAsync($"{inbox}/{notice.Id}", Ct)).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await bob.GetFromJsonAsync<OurChapter.Application.Journey.NoticeView[]>(inbox, Ct))!, n => n.Id == notice.Id);
        (await bob.PostAsync(Api + "notifications/read-all", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(0, await bob.GetFromJsonAsync<int>(Api + "notifications/unread", Ct));
    }
}
