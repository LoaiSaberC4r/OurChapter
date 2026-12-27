using System.Net;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Infrastructure.Persistence;
using System.Net.Http.Json;
using OurChapter.Application.Books;
using OurChapter.Application.Publishing;
using OurChapter.Domain;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task StudioPrintsPanoramaInBindingOrderAndIndependently()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        using var client = FreshClient();
        var (space, _, _) = await WithMemory(client);
        var user = (await client.GetFromJsonAsync<Application.Accounts.Profile>(Api + "account", Ct))!.Id;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<Infrastructure.Media.PrivateStorage>();
        // Synthetic 128x64 image, red left and blue right.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAIAAAABACAIAAABdtOgoAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAq0lEQVR4nO3RAQnAMBDAwC+rf8cdk3GU5RQEss7c7Zl3brZ1wN81AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBmANwBqANQBrANYArAFYA7AGYA3AGoA1AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBmANwBqANQBrANYArAFYA7AGYA3AGoA1AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBoz1ASjHAvxtVz5tAAAAAElFTkSuQmCC");
        var photo = Asset.Start(user, space, "shared", "image/png", png.Length, DateTimeOffset.UtcNow);
        photo.Append(0, png.Length);
        photo.Process(128, 64);
        await File.WriteAllBytesAsync(files.FilePath(photo.Id, "original"), png, Ct);
        db.Assets.Add(photo);
        await db.SaveChangesAsync(Ct);
        var pair = Guid.NewGuid();
        Canvas Half(int x) => new(Guid.NewGuid(), 800, 800, [
            new(Guid.NewGuid(), "photo", x, 0, 1600, 800, -1, Media: photo.Id,
                Style: new(Fit: "cover", Locked: true), Panorama: true)
        ], Schema: 2, Details: new(Spread: pair));
        var design = new Design("Spread", [Half(-800), Half(0)], Size: "square", Binding: new("rtl", []));
        var book = await Create(client, "books", new NewBook(Guid.NewGuid(), design));
        var warnings = await client.GetFromJsonAsync<Application.Library.Warning[]>(Api + $"books/{book.Id}/quality", Ct);
        Assert.DoesNotContain(warnings!, w => w.Code == "canvas.bounds");
        foreach (var both in new[] { true, false })
        {
            var options = new PrintSettings("square", HighQuality: true, Pages: both ? null : [design.Pages[1].Id]);
            var job = await Create(client, "exports", new OutputRequest(Guid.NewGuid(), "pdf", book.Id, options));
            await ProcessJobs();
            var bytes = await client.GetByteArrayAsync(Api + $"exports/{job.Id}/download", Ct);
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
            Assert.Equal(both ? 2 : 1, pdf.NumberOfPages);
            if (Environment.GetEnvironmentVariable("OC_REPORT_DIR") is string dir)
                await File.WriteAllBytesAsync(Path.Combine(dir, both ? "pair.sample" : "half.sample"), bytes, Ct);
        }
    }

    [Fact]
    public async Task StudioReplaysCheckpointsForHistoryUndoRestoreAndPrint()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        using var client = FreshClient();
        await WithMemory(client);
        var label = new Element(Guid.NewGuid(), "text", 10, 10, 600, 100, 0, Text: "Initial", FontSize: 36);
        var a = new Canvas(Guid.NewGuid(), 800, 1132, [label], Schema: 2, Details: new());
        var b = a with { Id = Guid.NewGuid(), Elements = [label with { Id = Guid.NewGuid(), Text = "Other" }] };
        var original = new Design("Archive", [a, b], Binding: new("ltr", []));
        var book = await Create(client, "books", new NewBook(Guid.NewGuid(), original));
        var path = $"books/{book.Id}/";
        async Task Replace(Canvas canvas, int position, string text, int version)
        {
            var edited = canvas with { Elements = [canvas.Elements[0] with { Text = text }] };
            (await client.PutAsJsonAsync(Api + path + "pages", new PageEdit(Guid.NewGuid(), version, edited, position), Ct))
                .EnsureSuccessStatusCode();
        }
        await Replace(a, 0, "First", 1);
        await Replace(b, 1, "Second", 2);
        await Replace(a, 0, "Third", 3);
        async Task Check(int number, string first, string second)
        {
            var revision = (await client.GetFromJsonAsync<Design>(Api + path + "revisions/" + number, Ct))!;
            Assert.Equal(first, revision.Pages[0].Elements[0].Text);
            Assert.Equal(second, revision.Pages[1].Elements[0].Text);
            var manifest = await client.GetFromJsonAsync<Manifest>(Api + path + "manifest?revision=" + number, Ct);
            Assert.Equal(2, manifest!.Pages.Length);
            foreach (var p in revision.Pages)
            {
                var page = (await client.GetFromJsonAsync<Canvas>(Api + path + $"pages/{p.Id}?revision={number}", Ct))!;
                Assert.Equal(p.Elements[0].Text, page.Elements[0].Text);
            }
        }
        await Check(2, "First", "Other");
        await Check(3, "First", "Second");
        await Check(4, "Third", "Second");
        await Create(client, path + "undo", new Transition(Guid.NewGuid(), 4));
        await Check(5, "First", "Second");
        await Create(client, path + "redo", new Transition(Guid.NewGuid(), 5));
        await Check(6, "Third", "Second");
        await Create(client, path + "revisions/2/restore", new Transition(Guid.NewGuid(), 6));
        await Check(7, "First", "Other");
        var pdf = await Create(client, "exports", new OutputRequest(Guid.NewGuid(), "pdf", book.Id, Revision: 3));
        var archive = await Create(client, "exports", new OutputRequest(Guid.NewGuid(), "world"));
        await ProcessJobs();
        using var document = UglyToad.PdfPig.PdfDocument.Open(await client.GetByteArrayAsync(Api + $"exports/{pdf.Id}/download", Ct));
        Assert.Contains("First", document.GetPage(1).Text);
        Assert.Contains("Second", document.GetPage(2).Text);
        using var file = new System.IO.Compression.ZipArchive(new MemoryStream(await client.GetByteArrayAsync(Api + $"exports/{archive.Id}/download", Ct)));
        var entry = file.GetEntry($"revisions/{book.Id}/3.json");
        Assert.NotNull(entry);
        using var stream = await entry.OpenAsync(Ct);
        using var json = await System.Text.Json.JsonDocument.ParseAsync(stream, cancellationToken: Ct);
        var pages = json.RootElement.GetProperty("design").GetProperty("Pages");
        Assert.Equal("First", pages[0].GetProperty("Elements")[0].GetProperty("Text").GetString());
        Assert.Equal("Second", pages[1].GetProperty("Elements")[0].GetProperty("Text").GetString());
    }

    [Fact]
    public async Task StudioRollsCheckpointsWithoutLosingPriorPages()
    {
        using var client = FreshClient();
        await WithMemory(client);
        var page = new Canvas(Guid.NewGuid(), 800, 1132, [], Schema: 2, Details: new());
        var second = page with { Id = Guid.NewGuid() };
        var design = new Design("Checkpoints", [page, second], Binding: new("ltr", []));
        var book = await Create(client, "books", new NewBook(Guid.NewGuid(), design));
        var root = Api + $"books/{book.Id}/";
        var next = RevisionHistory.MaxPatches + 2;
        for (var version = 1; version <= next; version++)
        {
            var slot = version % 2;
            var canvas = design.Pages[slot] with { Background = $"#{version:x6}" };
            var change = new PageEdit(Guid.NewGuid(), version, canvas, slot);
            (await client.PutAsJsonAsync(root + "pages", change, Ct)).EnsureSuccessStatusCode();
        }
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var stored = await db.Set<Revision>().IgnoreQueryFilters().Where(r => r.BookId == book.Id && r.Number >= next - 1)
            .OrderBy(r => r.Number).Select(r => r.Snapshot).ToListAsync(Ct);
        Assert.Equal([true, false, true], stored.Select(RevisionHistory.IsPatch));
        for (var revision = next - 1; revision <= next + 1; revision++)
        {
            var result = (await client.GetFromJsonAsync<Design>(root + "revisions/" + revision, Ct))!;
            for (var i = 0; i < 2; i++)
            {
                var expected = (revision - 1) % 2 == i ? revision - 1 : revision - 2;
                Assert.Equal($"#{expected:x6}", result.Pages[i].Background);
                var url = root + $"pages/{design.Pages[i].Id}?revision={revision}";
                Assert.Equal(result.Pages[i].Background, (await client.GetFromJsonAsync<Canvas>(url, Ct))!.Background);
            }
        }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    public async Task StudioDraftWorkload(int count)
    {
        using var client = FreshClient();
        await WithMemory(client);
        var pages = Enumerable.Range(1, count).Select(i => new Canvas(Guid.NewGuid(), 800, 1132,
            [new(Guid.NewGuid(), "text", 20, 30, 500, 100, 0, Text: $"Page {i}")], Schema: 2, Details: new())).ToArray();
        var design = new Design("Draft", pages, Binding: new("ltr", []));
        var receipt = await Create(client, "books", new NewBook(Guid.NewGuid(), design));
        var root = Api + $"books/{receipt.Id}/";
        var page = pages[^1];
        var samples = new List<double>();
        var commands = app.Commands;
        for (var n = 1; n <= 10; n++)
        {
            var edit = new PageEdit(Guid.NewGuid(), n, page with { Elements = [page.Elements[0] with { X = 20 + n }] }, count - 1);
            var started = Stopwatch.GetTimestamp();
            (await client.PutAsJsonAsync(root + "pages", edit, Ct)).EnsureSuccessStatusCode();
            samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        var queries = app.Commands - commands;
        var index = (await client.GetFromJsonAsync<Manifest>(root + "manifest", Ct))!;
        Assert.Equal(11, index.Version);
        Assert.Equal(count, index.Pages.Length);
        Assert.Equal(30, (await client.GetFromJsonAsync<Canvas>(root + "pages/" + page.Id, Ct))!.Elements[0].X);
        Assert.Equal(20, (await client.GetFromJsonAsync<Canvas>(root + "pages/" + page.Id + "?revision=1", Ct))!.Elements[0].X);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var bytes = await db.Database.SqlQuery<long>($"""
                SELECT SUM(DATALENGTH([Snapshot])) AS [Value] FROM [books].[Revisions]
                WHERE BookId = {receipt.Id} AND [Number] > 1
                """).SingleAsync(Ct);
        Assert.InRange(bytes, 1, 25000);
        Assert.Equal(25, (await client.GetFromJsonAsync<Design>(root + "revisions/6", Ct))!.Pages[^1].Elements[0].X);
        if (Environment.GetEnvironmentVariable("OC_STUDIO_REPORT") is string folder)
        {
            samples.Sort();
            await File.WriteAllTextAsync(Path.Combine(folder, $"studio-{count}.txt"),
                FormattableString.Invariant($"edits 10 p50-ms {samples[4]:F1} p95-ms {samples[9]:F1} commands {queries} revision-json-bytes {bytes}"), Ct);
        }
    }

    [Fact]
    public async Task StudioShelfSaveBookmarkAndQrAreScoped()
    {
        using var client = FreshClient();
        using var outsider = FreshClient();
        var (_, photo, _) = await WithMemory(client);
        await WithMemory(outsider);
        var page = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(Guid.NewGuid(), "photo", 0, 0, 400, 300, 1, 25, Media: photo, Style: new(Fit: "cover", Zoom: 2)),
            new(Guid.NewGuid(), "note", 400, 0, 200, 100, 2, Text: "private", Attachments: [new(photo, "photo")])
        ], Schema: 2, Details: new());
        var design = new Design("حكايتنا", [page], Cover: photo, Binding: new("rtl", []));
        var request = new NewBook(Guid.NewGuid(), design);
        var book = await Create(client, "books", request);
        Assert.Equal(book.Id, (await Create(client, "books", request)).Id);
        var shelf = await client.PostAsJsonAsync(Api + "books/search", new ShelfQuery("حكا", true), Ct);
        var card = Assert.Single((await shelf.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<BookInfo[]>(Ct))!);
        Assert.Equal(1, card.PageCount);
        var root = Api + $"books/{book.Id}/";
        (await client.PutAsJsonAsync(root + "bookmark", new Anchor(page.Id), Ct)).EnsureSuccessStatusCode();
        Assert.Equal(page.Id, (await client.GetFromJsonAsync<Manifest>(root + "manifest", Ct))!.Resume);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(root + "manifest", Ct)).StatusCode);
        var edit = new PageEdit(Guid.NewGuid(), 1, page with { Background = "#fff5e3" }, 0);
        (await client.PutAsJsonAsync(root + "pages", edit, Ct)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync(root + "pages", edit, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(root + "pages", edit with { Position = 1 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(root + "pages", edit with { Operation = Guid.NewGuid() }, Ct)).StatusCode);
        Assert.Equal(design.Snapshot(), (await client.GetFromJsonAsync<Design>(root + "revisions/1", Ct))!.Snapshot());
        var oldPage = root + $"pages/{page.Id}?revision=1";
        Assert.Null((await client.GetFromJsonAsync<Canvas>(oldPage, Ct))!.Background);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(oldPage, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(root + "manifest?revision=99", Ct)).StatusCode);
        Assert.Equal("rtl", (await client.GetFromJsonAsync<Manifest>(root + "manifest?revision=1", Ct))!.Binding!.Direction);
        var code = await Create(client, "qr", new ReferenceRequest(book.Id, "book"));
        var change = new Retarget(1, new(photo, "media"));
        var url = Api + "qr/" + code.Id;
        (await client.PutAsJsonAsync(url, change, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(url, change, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(photo, (await client.GetFromJsonAsync<TargetInfo>(url, Ct))!.Id);
        using var anonymous = hostForTest!.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, Ct)).StatusCode);
        using var document = new HttpRequestMessage(HttpMethod.Get, url);
        document.Headers.Add("Sec-Fetch-Dest", "document");
        document.Headers.Accept.ParseAdd("text/html");
        using var redirect = await anonymous.SendAsync(document, Ct);
        Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
        Assert.Equal("/qr/" + code.Id, redirect.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(url + "/image", Ct)).StatusCode);
        (await client.DeleteAsync(url, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url + "/image", Ct)).StatusCode);
    }
}
