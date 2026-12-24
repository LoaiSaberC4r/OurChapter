using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Accounts;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Application.Journey;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Persistence;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SealedAttachmentsRemainIsolatedAcrossRestart(bool both, bool restrict)
    {
        var root = Environment.GetEnvironmentVariable("OC_MEDIA_FIXTURES");
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_SCANNER") == null || root == null, "Requires scanner, fixtures and FFmpeg");
        using var a = FreshClient();
        using var b = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        var token = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", token, Ct)).EnsureSuccessStatusCode();
        var user = (await b.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        var voice = Recording(1);
        var id = await UploadBytes(a, voice, "audio/wav", true, "capsule");
        var files = new Dictionary<Guid, byte[]> { [id] = voice };
        foreach (var (name, type) in new[] { ("track.mp3", "audio/mpeg"), ("photo.mp4", "video/mp4") })
        {
            var bytes = await File.ReadAllBytesAsync(Path.Combine(root!, name), Ct);
            files.Add(await UploadBytes(a, bytes, type, scope: "capsule"), bytes);
        }
        await ProcessJobs();
        Assert.Equal("ready", (await a.GetFromJsonAsync<UploadState>(Api + "media/uploads/" + id, Ct))!.State);
        var book = await Create(a, "books/quick", new QuickBook(Guid.NewGuid(), "visible", [memory.Id]));
        var opens = app.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(5);
        var request = new DraftCapsule("time", null, user, opens, new Payload("letter", files.Keys.ToArray(), [memory.Id], [book.Id]), both);
        var capsule = await Create(a, "capsules", request);
        var path = Api + "capsules/" + capsule.Id;
        (await a.PostAsync(path + "/seal?version=1", null, Ct)).EnsureSuccessStatusCode();
        foreach (var client in new[] { a, b })
        {
            foreach (var key in files.Keys)
                Assert.Contains((await client.GetAsync(path + "/media/" + key, Ct)).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
            foreach (var url in new[] { path + "/contents", path + "/media/" + id, Api + "media/uploads/" + id,
                Api + "media/" + id, Api + "media/" + id + "?preview=true" })
                Assert.Contains((await client.GetAsync(url, Ct)).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
            Assert.DoesNotContain((await client.GetFromJsonAsync<AssetInfo[]>(Api + "media", Ct))!, x => x.Id == id);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Api + "qr", new ReferenceRequest(id, "media"), Ct)).StatusCode);
            (await client.GetAsync(Api + "memories/" + memory.Id, Ct)).EnsureSuccessStatusCode();
        }
        var design = (await a.GetFromJsonAsync<BookView>(Api + "books/" + book.Id, Ct))!.Design;
        Assert.Equal(HttpStatusCode.NotFound, (await a.PutAsJsonAsync(Api + "books/" + book.Id + "/canvas",
            new BookEdit(Guid.NewGuid(), 1, design with { Soundtrack = id }), Ct)).StatusCode);
        foreach (var kind in new[] { "personal", "world" })
        {
            var package = await Create(a, "exports", new OutputRequest(Guid.NewGuid(), kind));
            await ProcessJobs();
            using var zip = new ZipArchive(new MemoryStream(await a.GetByteArrayAsync(Api + "exports/" + package.Id + "/download", Ct)));
            foreach (var key in files.Keys) Assert.Null(zip.GetEntry("originals/" + key));
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".json", StringComparison.Ordinal)))
            {
                using var reader = new StreamReader(entry.Open());
                var json = await reader.ReadToEndAsync(Ct);
                foreach (var key in files.Keys) Assert.DoesNotContain(key.ToString(), json);
                Assert.DoesNotContain("letter", json);
            }
        }
        using var audit = app.Services.CreateScope();
        var db = audit.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var notices = db.Notices.Where(n => n.Source == capsule.Id);
        Assert.False(await notices.AnyAsync(Ct));
        if (restrict) await Create(b, "privacy", new PrivacyInput("memory", memory.Id));
        for (var i = 0; i < 2; i++)
        {
            await using var restarted = app.WithWebHostBuilder(w => w.ConfigureServices(s =>
                s.AddSingleton<TimeProvider>(new CalendarClock(opens.AddSeconds(i)))));
            for (var j = 0; j < 120; j++)
            {
                using var turn = restarted.Services.CreateScope();
                if (!await turn.ServiceProvider.GetRequiredService<JobPump>().Once(Ct)) break;
            }
            foreach (var original in new[] { a, b })
            {
                using var client = restarted.CreateClient();
                client.DefaultRequestHeaders.Authorization = original.DefaultRequestHeaders.Authorization;
                var denied = restrict || original == a && !both;
                var contents = await client.GetAsync(path + "/contents", Ct);
                if (denied) Assert.Contains(contents.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
                else
                {
                    var payload = (await contents.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Payload>(Ct))!;
                    Assert.Equal("letter", payload.Letter);
                    Assert.Equal(memory.Id, Assert.Single(payload.Memories));
                    Assert.Equal(book.Id, Assert.Single(payload.Books));
                    Assert.Equal(files.Keys, payload.Media);
                }
                foreach (var (key, expected) in files)
                {
                    var response = await client.GetAsync(path + "/media/" + key, Ct);
                    if (denied) Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
                    else Assert.Equal(expected, await response.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync(Ct));
                }
            }
            Assert.Equal(restrict ? 0 : both ? 2 : 1, await notices.CountAsync(Ct));
        }
    }
}
