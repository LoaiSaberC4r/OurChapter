using System.Net;
using System.Net.Http.Json;
using OurChapter.Application.Books;
using OurChapter.Application.Publishing;
using OurChapter.Domain;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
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
