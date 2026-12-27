using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Application.Books;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Theory]
    [InlineData(1200, 600, 101.6, 101.6, true, false)]
    [InlineData(1200, 600, 101.6, 101.6, false, true)]
    [InlineData(1199, 600, 101.6, 101.6, true, true)]
    [InlineData(600, 1200, 101.6, 101.6, true, false)]
    public void PrintResolutionUsesActualImageArea(int width, int height, double mmX, double mmY, bool high, bool expected)
    {
        Assert.Equal(expected, Infrastructure.Publishing.PrintRenderer.BelowPrintResolution(width, height, mmX, mmY, high));
    }

    [Fact]
    public void PrintResolutionAccountsForFillAndZoom()
    {
        var cover = new Domain.Appearance(Fit: "cover");
        Assert.True(Infrastructure.Publishing.PrintRenderer.BelowPrintResolution(1200, 600, 101.6, 101.6, true, crop: cover));
        Assert.False(Infrastructure.Publishing.PrintRenderer.BelowPrintResolution(1200, 1200, 101.6, 101.6, true, crop: cover));
        Assert.True(Infrastructure.Publishing.PrintRenderer.BelowPrintResolution(1200, 1200, 101.6, 101.6, true, crop: cover with { Zoom = 2 }));
    }

    [Fact]
    public async Task ResizingRequiresAnAuthorizedFullLayoutPreview()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        using var c = FreshClient();
        var (_, _, memory) = await WithMemory(c);
        var book = await Create(c, "books/quick", new QuickBook(Guid.NewGuid(), "size", [memory.Id]));
        var path = "books/" + book.Id;
        var original = (await c.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design;
        var resized = original with { Size = "A5", Landscape = true };
        var edit = new BookEdit(Guid.NewGuid(), 1, resized);
        Task<HttpResponseMessage> Save(BookEdit change) => c.PutAsJsonAsync(Api + path + "/canvas", change, Ct);
        Assert.Equal(HttpStatusCode.Conflict, (await Save(edit)).StatusCode);
        var command = new OurChapter.Api.PreviewRequest(Guid.NewGuid(), "A5", true);
        var preview = await Create(c, path + "/preview", command);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Api + path + "/preview", command with { Size = "square" }, Ct)).StatusCode);
        edit = edit with { LayoutPreview = preview.Id };
        Assert.Equal(HttpStatusCode.Conflict, (await Save(edit)).StatusCode);
        await ProcessJobs();
        (await c.GetAsync(Api + "exports/" + preview.Id + "/download", Ct)).EnsureSuccessStatusCode();
        var changed = resized with { Pages = [resized.Pages[0] with { Background = "#118899" }] };
        Assert.Equal(HttpStatusCode.Conflict, (await Save(edit with { Design = changed })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Save(edit with { Design = resized with { Landscape = false } })).StatusCode);
        (await Save(edit)).EnsureSuccessStatusCode();
        (await Save(edit)).EnsureSuccessStatusCode();
        var saved = (await c.GetFromJsonAsync<BookView>(Api + path, Ct))!;
        Assert.Equal(2, saved.Version);
        Assert.Equal("A5", saved.Design.Size);
        Assert.True(saved.Design.Landscape);
    }

    [Fact]
    public async Task RedoTrailPersistsBetweenRequestsAndEndsAtPartnerEdit()
    {
        using var a = FreshClient();
        using var b = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        var token = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", token, Ct)).EnsureSuccessStatusCode();
        var book = await Create(a, "books/quick", new QuickBook(Guid.NewGuid(), "one", [memory.Id]));
        var path = "books/" + book.Id;
        var design = (await a.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design;
        async Task Save(HttpClient author, int version, string title)
        {
            var command = new BookEdit(Guid.NewGuid(), version, design with { Title = title });
            var result = await author.PutAsJsonAsync(Api + path + "/canvas", command, Ct);
            result.EnsureSuccessStatusCode();
            var repeated = await author.PutAsJsonAsync(Api + path + "/canvas", command, Ct);
            Assert.Equal(await result.Content.ReadFromJsonAsync<Receipt>(Ct),
                await repeated.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Receipt>(Ct));
            Assert.Equal(HttpStatusCode.Conflict, (await author.PutAsJsonAsync(Api + path + "/canvas",
                command with { Design = design with { Title = "different" } }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await author.PostAsJsonAsync(Api + path + "/finalize",
                new Transition(command.Operation, version + 1), Ct)).StatusCode);
        }
        await Save(a, 1, "two");
        await Save(a, 2, "three");
        async Task Move(string action, int version, string expected)
        {
            var result = await Create(a, path + "/" + action, new Transition(Guid.NewGuid(), version));
            Assert.Equal(version + 1, result.Version);
            var current = (await b.GetFromJsonAsync<BookView>(Api + path, Ct))!;
            Assert.Equal(expected, current.Design.Title);
            Assert.Equal(version + 1, current.Version);
        }
        await Move("undo", 3, "two");
        await Move("undo", 4, "one");
        Assert.Equal(HttpStatusCode.Conflict, (await b.PostAsJsonAsync(Api + path + "/redo", new Transition(Guid.NewGuid(), 5), Ct)).StatusCode);
        await Move("redo", 5, "two");
        await Move("redo", 6, "three");
        await Move("undo", 7, "two");
        await Save(b, 8, "partner");
        foreach (var action in new[] { "undo", "redo" })
            Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync(Api + path + "/" + action, new Transition(Guid.NewGuid(), 9), Ct)).StatusCode);
        Assert.Equal("partner", (await a.GetFromJsonAsync<BookView>(Api + path, Ct))!.Design.Title);
        var history = await a.GetFromJsonAsync<RevisionInfo[]>(Api + path + "/revisions?after=2", Ct);
        Assert.Equal(Enumerable.Range(3, 7), history!.Select(x => x.Number));
    }

    [Fact]
    public async Task SourceRefreshCannotApplyStaleMemoryOrDuplicateAnEdit()
    {
        using var c = FreshClient();
        var (_, _, memory) = await WithMemory(c);
        var quick = new QuickBook(Guid.NewGuid(), "race", [memory.Id]);
        var book = await Create(c, "books/quick", quick);
        Assert.Equal(book, await Create(c, "books/quick", quick));
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Api + "books/quick", quick with { Title = "different" }, Ct)).StatusCode);
        var path = Api + "books/" + book.Id;
        var design = (await c.GetFromJsonAsync<BookView>(path, Ct))!.Design;
        var url = path + "/pages/" + design.Pages.Single().Id + "/source";
        var original = Api + "memories/" + memory.Id;
        var source = (await c.GetFromJsonAsync<MemoryView>(original, Ct))!;
        var command = new RefreshSource(Guid.NewGuid(), 1, 1, ["title"]);
        var gate = new CommitBarrier();
        await using var host = app.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddDbContext<OurChapterDbContext>(o => o.AddInterceptors(gate))));
        using var paused = host.CreateClient();
        paused.DefaultRequestHeaders.Authorization = c.DefaultRequestHeaders.Authorization;
        var pending = paused.PostAsJsonAsync(url, command, Ct);
        try
        {
            await Task.WhenAny(gate.Staged.Task, pending).WaitAsync(TimeSpan.FromSeconds(30), Ct);
            Assert.True(gate.Staged.Task.IsCompletedSuccessfully);
            (await c.PutAsJsonAsync(original + "?version=1", source.Content with { Title = "updated" }, Ct)).EnsureSuccessStatusCode();
        }
        finally { gate.Resume.TrySetResult(); }
        Assert.Equal(HttpStatusCode.Conflict, (await pending).StatusCode);
        var preview = (await c.GetFromJsonAsync<RefreshPreview>(url, Ct))!;
        Assert.Equal(1, preview.Version);
        Assert.Equal(2, preview.SourceVersion);
        var retry = command with { SourceVersion = 2 };
        var response = await c.PostAsJsonAsync(url, retry, Ct);
        var repeat = await c.PostAsJsonAsync(url, retry, Ct);
        Assert.Equal(await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Receipt>(Ct),
            await repeat.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Receipt>(Ct));
        var result = (await c.GetFromJsonAsync<BookView>(path, Ct))!;
        Assert.Equal(2, result.Version);
        Assert.Contains(result.Design.Pages.Single().Elements, e => e.Text == "updated");
    }
}
