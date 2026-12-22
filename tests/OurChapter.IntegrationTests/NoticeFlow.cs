using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Accounts;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Application.Journey;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using System.Net;
using System.Net.Http.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task ResolutionChecksRecipientAvailabilityAndAggregation()
    {
        using var a = FreshClient();
        using var b = FreshClient();
        var (_, photo, memory) = await WithMemory(a);
        var invitation = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invitation, Ct)).EnsureSuccessStatusCode();
        var inbox = Api + "notifications";
        var shared = await Create(a, "interactions", new InteractionInput("memory", memory.Id, "shared-favorite"));
        await Create(a, "interactions", new InteractionInput("memory", memory.Id, "favorite"));
        var interactions = Api + "interactions?target=" + memory.Id + "&resource=memory";
        var visible = (await b.GetFromJsonAsync<InteractionView[]>(interactions, Ct))!;
        Assert.Equal(shared.Id, Assert.Single(visible).Id);
        (await b.DeleteAsync(Api + "interactions/" + shared.Id, Ct)).EnsureSuccessStatusCode();
        Assert.Empty((await b.GetFromJsonAsync<InteractionView[]>(interactions, Ct))!);
        await Create(a, "interactions", new InteractionInput("memory", memory.Id, "comment", "private"));
        await Create(a, "interactions", new InteractionInput("memory", memory.Id, "reaction", "❤️"));
        var book = await Create(a, "books/quick", new QuickBook(Guid.NewGuid(), "chapters", [memory.Id]));
        var url = Api + "books/" + book.Id;
        var design = (await a.GetFromJsonAsync<BookView>(url, Ct))!.Design;
        for (int i = 1; i <= 3; i++)
            (await a.PutAsJsonAsync(url + "/canvas", new BookEdit(Guid.NewGuid(), i, design with { Title = "saved " + i }), Ct)).EnsureSuccessStatusCode();
        var file = await Create(b, "exports", new OutputRequest(Guid.NewGuid(), "memory", memory.Id));
        await ProcessJobs();
        var notifications = (await b.GetFromJsonAsync<NoticeView[]>(inbox, Ct))!;
        string Link(string kind) => inbox + "/" + Assert.Single(notifications, n => n.Kind == kind).Id + "/target";
        foreach (var (kind, resource, id) in new[] { ("comment", "memory", memory.Id), ("reaction", "memory", memory.Id),
            ("book", "book", book.Id), ("export", "export", file.Id) })
        {
            Assert.Equal(new NoticeTarget(resource, id), await b.GetFromJsonAsync<NoticeTarget>(Link(kind), Ct));
            Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(Link(kind), Ct)).StatusCode);
        }
        var request = await Create(a, "deleted", new RemovalInput("memory", memory.Id, 1));
        (await a.PostAsync(Api + "deleted/" + request.Id + "/request?version=1", null, Ct)).EnsureSuccessStatusCode();
        foreach (var kind in new[] { "comment", "reaction", "export" })
            Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(Link(kind), Ct)).StatusCode);
        notifications = (await b.GetFromJsonAsync<NoticeView[]>(inbox, Ct))!;
        Assert.Equal(new NoticeTarget("approval", request.Id), await b.GetFromJsonAsync<NoticeTarget>(Link("approval"), Ct));
        (await b.PostAsync(Api + "deleted/" + request.Id + "/reject?version=2", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(Link("approval"), Ct)).StatusCode);
        await Create(a, "privacy", new PrivacyInput("media", photo));
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(Link("book"), Ct)).StatusCode);
        Assert.Equal(new NoticeTarget("account-history"), await b.GetFromJsonAsync<NoticeTarget>(Link("security"), Ct));
    }

    [Fact]
    public async Task LocalCalendarCountsEmptyDeletedAndRestrictedLibrary()
    {
        await using var host = app.WithWebHostBuilder(w => w.ConfigureServices(s =>
            s.AddSingleton<TimeProvider>(new CalendarClock(DateTimeOffset.UtcNow))));
        using var c = host.CreateClient();
        await SignedIn(Address(), c);
        var profile = (await c.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        var (_, photo) = await PendingSpace(c, profile.Id);
        var url = Api + "journey";
        var empty = (await c.GetFromJsonAsync<JourneyStats>(url, Ct))!;
        Assert.Empty(empty.ByYear);
        Assert.Equal((0, 1, 0, 0), (empty.Memories, empty.Photos, empty.Books, empty.Locations));
        var local = DateTimeOffset.UtcNow;
        var east = TimeZoneInfo.ConvertTime(local, TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati"));
        var west = TimeZoneInfo.ConvertTime(local, TimeZoneInfo.FindSystemTimeZoneById("Pacific/Honolulu"));
        Assert.Equal(1, (east.Date - west.Date).Days);
        async Task<int?> Days(string zone)
        {
            (await c.PutAsJsonAsync(Api + "account", new Preferences("zone", "en", zone, false), Ct)).EnsureSuccessStatusCode();
            return (await c.GetFromJsonAsync<JourneyStats>(url, Ct))!.Days;
        }
        Assert.Equal(1, await Days("Pacific/Kiritimati") - await Days("Pacific/Honolulu"));
        var category = (await c.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.First().Id;
        var input = new OurChapter.Domain.MemoryContent("shared", new(2024, 2, 29), [photo.Id], [category], Location: "group");
        var item = await Create(c, "memories", input);
        Assert.Equal(1, (await c.GetFromJsonAsync<JourneyStats>(url, Ct))!.ByYear[2024]);
        await Create(c, "deleted", new RemovalInput("memory", item.Id, 1));
        var deleted = (await c.GetFromJsonAsync<JourneyStats>(url, Ct))!;
        Assert.Empty(deleted.ByYear);
        Assert.Equal((0, 1, 0), (deleted.Memories, deleted.Photos, deleted.Locations));
        Assert.Equal(0, (await c.GetFromJsonAsync<YearReview>(url + "/review/2024", Ct))!.Total);
        await Create(c, "privacy", new PrivacyInput("media", photo.Id));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(url + "/review/2024", Ct)).StatusCode);
    }
}
