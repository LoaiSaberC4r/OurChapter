using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Infrastructure.Media;
using OurChapter.Infrastructure.Persistence;
using System.Net.Http.Json;
using OurChapter.Application;
using OurChapter.Application.Books;
using OurChapter.Application.Journey;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using UglyToad.PdfPig;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task RevokeQueuedPrintCancelsJobAndBlocksDownload()
    {
        using var c = FreshClient();
        await WithMemory(c);
        var design = new Design("Cancel", [new(Guid.NewGuid(), 500, 500, [new(Guid.NewGuid(), "text", 0, 0, 300, 100, 1, Text: "Test")])]);
        var book = await Create(c, "books", new NewBook(Guid.NewGuid(), design));
        var job = await Create(c, "exports", new OutputRequest(Guid.NewGuid(), "pdf", book.Id));
        (await c.DeleteAsync(Api + $"exports/{job.Id}", Ct)).EnsureSuccessStatusCode();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        Assert.True(await db.Jobs.AnyAsync(x => x.Target == job.Id && x.Cancelled && x.Done, Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(Api + $"exports/{job.Id}/download", Ct)).StatusCode);
    }

    [Fact]
    public async Task FailedPrintDiscardsPrivatePartsAndDoesNotPromote()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        using var c = FreshClient();
        var (_, photo, _) = await WithMemory(c);
        var design = new Design("Fault", [new(Guid.NewGuid(), 500, 500, [new(Guid.NewGuid(), "photo", 0, 0, 300, 300, 1, Media: photo)])]);
        var book = await Create(c, "books", new NewBook(Guid.NewGuid(), design));
        var job = await Create(c, "exports", new OutputRequest(Guid.NewGuid(), "pdf", book.Id, new("A4", false, false), 1));
        using var scope = app.Services.CreateScope();
        var files = scope.ServiceProvider.GetRequiredService<IPrivateVolume>();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var before = Directory.GetFiles(files.Root, "*.tmp").ToHashSet();
        var thumb = files.FilePath(photo, "thumb");
        File.Move(thumb, thumb + ".offline");
        try
        {
            await ProcessJobs();
            Assert.True(await db.Jobs.AsNoTracking().AnyAsync(x => x.Target == job.Id && x.Attempts > 0 && !x.Done, Ct));
            Assert.Empty(Directory.GetFiles(files.Root, "*.tmp").Except(before));
            Assert.False(File.Exists(files.FilePath(job.Id, "pdf")));
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(Api + $"exports/{job.Id}/download", Ct)).StatusCode);
        }
        finally
        {
            File.Move(thumb + ".offline", thumb);
            (await c.DeleteAsync(Api + $"exports/{job.Id}", Ct)).EnsureSuccessStatusCode();
        }
    }

    [Theory]
    [InlineData(false, "A4", false)]
    [InlineData(true, "square", true)]
    public async Task StaticCanvasPrint(bool high, string size, bool landscape)
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        using var c = FreshClient();
        var (_, photo, _) = await WithMemory(c);
        var canvas = new Canvas(Guid.NewGuid(), 1000, 1000, [
            new(Guid.NewGuid(), "shape", 50, 50, 350, 350, 1, Icon: "ellipse", Color: "#207040"),
            new(Guid.NewGuid(), "shape", 155, 155, 140, 140, 2, Icon: "diamond", Color: "#FF9900", Rotation: 45),
            new(Guid.NewGuid(), "photo", 500, 50, 400, 350, 2, Media: photo),
            new(Guid.NewGuid(), "frame", 500, 50, 400, 350, 3, Color: "#A02040"),
            new(Guid.NewGuid(), "sticker", 100, 450, 200, 200, 1, Icon: "heart", Color: "#D01050", Animation: "fade"),
            new(Guid.NewGuid(), "decoration", 500, 450, 200, 200, 1, Icon: "star", Color: "#1144AA"),
            new(Guid.NewGuid(), "date", 50, 710, 700, 60, 3, Text: "2026-02-15", Font: "monospace", FontSize: 28),
            new(Guid.NewGuid(), "text", 60, 790, 880, 105, 3, Text: "Chapter ذكرى", Rotation: 4, FontSize: 40, Bold: true, Italic: true),
            new(Guid.NewGuid(), "note", 10, 10, 500, 500, 5, Text: "PrivateNote"),
            new(Guid.NewGuid(), "shape", 0, 0, 1000, 1000, 10, Color: "#000000", Print: false)
        ], Background: "#FAF0DE");
        var design = new Design("Print", [new(Guid.NewGuid(), 500, 500, []), canvas]);
        var book = await Create(c, "books", new NewBook(Guid.NewGuid(), design));
        var request = new OutputRequest(Guid.NewGuid(), "pdf", book.Id, new(size, landscape, high, [canvas.Id], true), 1);
        var job = await Create(c, "exports", request);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Api + "exports", request with { Print = null }, Ct)).StatusCode);
        await ProcessJobs();
        var bytes = await c.GetByteArrayAsync(Api + $"exports/{job.Id}/download", Ct);
        using var pdf = PdfDocument.Open(bytes);
        Assert.Equal(1, pdf.NumberOfPages);
        var page = pdf.GetPage(1);
        Assert.True(page.NumberOfImages > 0);
        Assert.Contains("2026-02-15", page.Text);
        Assert.DoesNotContain("PrivateNote", page.Text);
        Assert.Equal(design.Snapshot(), (await c.GetFromJsonAsync<Design>(Api + $"books/{book.Id}/revisions/1", Ct))!.Snapshot());
        if (Environment.GetEnvironmentVariable("OC_REPORT_DIR") is string root)
            await File.WriteAllBytesAsync(Path.Combine(root, size + ".sample"), bytes, Ct);
    }

    private async Task StudioWorkflow(HttpClient alice, HttpClient bob, Guid photo, Guid category, Guid qr)
    {
        var data = new MemoryContent("First", new(2024, 3, 4), [photo], [category], Description: "Original");
        var original = await Create(alice, "memories", data);
        var book = await Create(alice, "books/quick", new QuickBook(Guid.NewGuid(), "One", [original.Id]));
        var path = "books/" + book.Id;
        var before = (await bob.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design;
        var page = before.Pages.Single();
        (await bob.PutAsJsonAsync(Api + "memories/" + original.Id + "?version=1", data with { Title = "Second", Description = "New" }, Ct)).EnsureSuccessStatusCode();
        var source = path + "/pages/" + page.Id + "/source";
        var preview = (await alice.GetFromJsonAsync<RefreshPreview>(Api + source, Ct))!;
        Assert.Contains(preview.Current.Elements, e => e.Text == "First");
        Assert.Contains(preview.Proposed.Elements, e => e.Text == "Second");
        var applied = await Create(alice, source, new RefreshSource(Guid.NewGuid(), 1, 2, ["title"]));
        var updated = (await bob.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design;
        Assert.Contains(updated.Pages[0].Elements, e => e.Text == "Second");
        Assert.Contains(updated.Pages[0].Elements, e => e.Text == "Original");
        var print = new Canvas(Guid.NewGuid(), 800, 1000, [
            new(Guid.NewGuid(), "photo", 50, 10, 500, 400, 0, Media: photo),
            new(Guid.NewGuid(), "qr", 50, 450, 260, 260, 2, Qr: qr),
            new(Guid.NewGuid(), "text", 50, 790, 700, 100, 3, Text: "Chapter ذكرى", Rotation: 3, FontSize: 32, Link: "https://example.test/story")
        ], Transition: "flip");
        var printEdit = new PageEdit(Guid.NewGuid(), applied.Version, print, 1);
        (await bob.PutAsJsonAsync(Api + path + "/pages", printEdit, Ct)).EnsureSuccessStatusCode();
        var quality = await alice.GetFromJsonAsync<Application.Library.Warning[]>(Api + path + "/quality", Ct);
        Assert.Contains(quality!, w => w.Code == "text.mixedDirection");
        Assert.DoesNotContain(quality!, w => w.Code == "qr.invalid");
        var changes = await alice.GetFromJsonAsync<Difference[]>(Api + path + "/versions/compare?from=1&to=3", Ct);
        Assert.Contains(changes!, change => change.Id == print.Id && change.Change == "added");
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsJsonAsync(Api + path + "/undo", new Transition(Guid.NewGuid(), 3), Ct)).StatusCode);
        await Create(bob, path + "/undo", new Transition(Guid.NewGuid(), 3));
        await Create(bob, path + "/redo", new Transition(Guid.NewGuid(), 4));
        await Create(alice, path + "/finalize", new Transition(Guid.NewGuid(), 5));
        await Create(bob, path + "/reopen", new Transition(Guid.NewGuid(), 6));
        await Create(alice, path + "/revisions/1/restore", new Transition(Guid.NewGuid(), 7));
        var info = (await alice.GetFromJsonAsync<BookInfo[]>(Api + "books", Ct))!.Single(x => x.Id == book.Id);
        Assert.True(info.Created <= info.Updated);
        Assert.Single((await alice.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design.Pages);
        var job = await Create(alice, "exports", new OutputRequest(Guid.NewGuid(), "pdf", book.Id, new("A5", true, true, [print.Id], true), 6));
        var sample = await Create(bob, path + "/preview", new { operation = Guid.NewGuid(), size = "square", page = page.Id });
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await ProcessJobs();
        var bytes = await alice.GetByteArrayAsync(Api + "exports/" + job.Id + "/download", Ct);
        var square = await bob.GetByteArrayAsync(Api + "exports/" + sample.Id + "/download", Ct);
        if (Environment.GetEnvironmentVariable("OC_REPORT_DIR") is string dir)
        {
            timer.Stop();
            var png = await alice.GetByteArrayAsync(Api + $"qr/{qr}/image", Ct);
            await File.WriteAllBytesAsync(Path.Combine(dir, "scan.sample"), png, Ct);
            await File.WriteAllBytesAsync(Path.Combine(dir, "print.sample"), bytes, Ct);
            await File.WriteAllTextAsync(Path.Combine(dir, "print.log"), timer.ElapsedMilliseconds + " " + qr, Ct);
        }
        using var doc = PdfDocument.Open(bytes);
        using var previewDoc = PdfDocument.Open(square);
        Assert.Equal(1, doc.NumberOfPages);
        Assert.InRange((double)previewDoc.GetPage(1).Width, 593, 598);
        Assert.InRange((double)previewDoc.GetPage(1).Height, 593, 598);
        var p = doc.GetPage(1);
        Assert.InRange((double)p.Width, 593, 598);
        Assert.InRange((double)p.Height, 417, 423);
        Assert.True(p.GetImages().Count() >= 2);
        Assert.Contains(p.Letters, l => l.Value == "C");
        Assert.Contains(p.Letters, l => !string.IsNullOrWhiteSpace(l.FontName));
        Assert.Contains("https://example.test/story", System.Text.Encoding.Latin1.GetString(bytes));
        var output = (await alice.GetFromJsonAsync<OutputInfo>(Api + "exports/" + job.Id, Ct))!;
        Assert.Equal("print.resolution", output.Warning);
        Assert.False(output.Rights.CopiesRecallable);
        Assert.False(output.Rights.ExternalAudioExtractionAllowed);
        Assert.True(output.Rights.ExternalVideoRequiresVisiblePlayer);
        (await alice.DeleteAsync(Api + "exports/" + job.Id, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(Api + "exports/" + job.Id + "/download", Ct)).StatusCode);

        // Save a book-only dedication and a reordered composition after revision recovery.
        var ornament = new Element(Guid.NewGuid(), "decoration", 30, 60, 90, 90, 1, Icon: "★");
        var dedication = new Canvas(Guid.NewGuid(), 800, 1000, [
            ornament, ornament with { Id = Guid.NewGuid(), X = 680, Rotation = 45, Width = 80, Layer = 4 },
            new(Guid.NewGuid(), "frame", 20, 20, 760, 960, 0),
            new(Guid.NewGuid(), "shape", 240, 300, 320, 100, 2),
            new(Guid.NewGuid(), "text", 100, 310, 600, 90, 3, Text: "إهداء", Alignment: "center"),
            new(Guid.NewGuid(), "date", 200, 420, 400, 60, 5, Text: "2024")
        ], Chapter: "مقدمة", Background: "#FFFFEE");
        var revision = before with { Cover = photo, Pages = [dedication, page, print] };
        (await alice.PutAsJsonAsync(Api + path + "/canvas", new BookEdit(Guid.NewGuid(), info.Version, revision), Ct)).EnsureSuccessStatusCode();
        var saved = (await bob.GetFromJsonAsync<BookView>(Api + path, Ct))!;
        Assert.Equal(revision.Snapshot(), saved.Design.Snapshot());
        var reorder = revision with { Pages = [print, dedication] };
        (await bob.PutAsJsonAsync(Api + path + "/canvas", new BookEdit(Guid.NewGuid(), saved.Version, reorder), Ct)).EnsureSuccessStatusCode();
        Assert.Equal(reorder.Snapshot(), (await alice.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design.Snapshot());
    }
    private async Task BothRecipients(HttpClient alice, HttpClient bob, Guid recipient)
    {
        var data = new DraftCapsule("two", null, recipient, DateTimeOffset.UtcNow.AddDays(1), new("private", [], [], []), true);
        var draft = await Create(alice, "capsules", data);
        var path = Api + "capsules/" + draft.Id;
        var edited = data with { Version = 1, Opens = DateTimeOffset.UtcNow.AddSeconds(3) };
        (await alice.PutAsJsonAsync(path, edited, Ct)).EnsureSuccessStatusCode();
        (await alice.PostAsync(path + "/seal?version=2", null, Ct)).EnsureSuccessStatusCode();
        Assert.False((await alice.PutAsJsonAsync(path, edited with { Version = 3 }, Ct)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync(path + "/contents", Ct)).StatusCode);
        await Task.Delay(TimeSpan.FromSeconds(3.1), Ct);
        await ProcessJobs();
        foreach (var c in new[] { alice, bob })
        {
            Assert.Equal("private", (await c.GetFromJsonAsync<Payload>(path + "/contents", Ct))!.Letter);
            Assert.Single((await c.GetFromJsonAsync<NoticeView[]>(Api + "notifications", Ct))!, n => n.Source == draft.Id);
        }
    }
}
