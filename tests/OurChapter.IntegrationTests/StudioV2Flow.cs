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
        if (Environment.GetEnvironmentVariable("OC_STUDIO_REPORT") is string folder)
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            var bytes = await db.Database.SqlQuery<long>($"""
                SELECT SUM(DATALENGTH([Snapshot])) AS [Value] FROM [books].[Revisions]
                WHERE BookId = {receipt.Id} AND [Number] > 1
                """).SingleAsync(Ct);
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
    }
}
