using System.Net;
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
