using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Domain;
using OurChapter.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private sealed class CalendarClock(DateTimeOffset value) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => value;
    }

    private async Task<(Receipt Space, Asset Photo)> PendingSpace(HttpClient a, Guid user)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var image = Convert.FromBase64String("/9j/4AAQSkZJRgABAgAAAQABAAD//gAPTGF2YzYzLjEuMTAwAP/bAEMACAQEBAQEBQUFBQUFBgYGBgYGBgYGBgYGBgcHBwgICAcHBwYGBwcICAgICQkJCAgICAkJCgoKDAwLCw4ODhERFP/EAE0AAQEAAAAAAAAAAAAAAAAAAAAHAQEBAQAAAAAAAAAAAAAAAAAABQcQAQAAAAAAAAAAAAAAAAAAAAARAQAAAAAAAAAAAAAAAAAAAAD/wAARCABAAEADASIAAhEAAxEA/9oADAMBAAIRAxEAPwCOAN/SgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAH/2Q==");
        var photo = Asset.Start(user, null, "staged", "image/jpeg", image.Length, DateTimeOffset.UtcNow);
        photo.Append(0, image.Length);
        photo.Process(64, 64);
        var files = scope.ServiceProvider.GetRequiredService<Infrastructure.Media.PrivateStorage>();
        foreach (var variant in new[] { "original", "thumb" }) await File.WriteAllBytesAsync(files.FilePath(photo.Id, variant), image, Ct);
        db.Assets.Add(photo);
        db.Catalog.Add(CatalogItem.Create("category", "Sample", "عينة", null));
        await db.SaveChangesAsync(Ct);
        var space = await Create(a, "space", new Personalize("private", photo.Id, new(2020, 2, 29)));
        return (space, photo);
    }

    private async Task<(Guid Space, Guid Photo, Receipt Memory)> WithMemory(HttpClient c)
    {
        await SignedIn(Address(), c);
        var person = (await c.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        var (space, photo) = await PendingSpace(c, person.Id);
        var category = (await c.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.First().Id;
        var memory = await Create(c, "memories", new MemoryContent("before", new(2020, 2, 29), [photo.Id], [category]));
        return (space.Id, photo.Id, memory);
    }

    [Fact]
    public async Task MemoryAcceptsOneHundredDistinctPhotoReferencesWithAPrimary()
    {
        using var client = FreshClient();
        var (space, photo, memory) = await WithMemory(client);
        var prior = (await client.GetFromJsonAsync<MemoryView>(Api + "memories/" + memory.Id, Ct))!;
        var user = (await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        var storage = scope.ServiceProvider.GetRequiredService<Infrastructure.Media.PrivateStorage>();
        var path = storage.FilePath(photo, "original");
        var length = (int)new FileInfo(path).Length;
        var ids = new List<Guid> { photo };
        for (int i = 0; i < 100; i++)
        {
            var copy = Asset.Start(user, space, "shared", "image/jpeg", length, now);
            copy.Append(0, length);
            copy.Process(64, 64);
            foreach (var variant in new[] { "original", "thumb" }) File.Copy(path, storage.FilePath(copy.Id, variant));
            db.Assets.Add(copy);
            ids.Add(copy.Id);
        }
        await db.SaveChangesAsync(Ct);
        var input = prior.Content with { Photos = ids.Take(100).ToArray(), Primary = ids[99] };
        var result = await Create(client, "memories", input);
        var saved = (await client.GetFromJsonAsync<MemoryView>(Api + "memories/" + result.Id, Ct))!;
        Assert.Equal(input.Photos, saved.Content.Photos);
        Assert.Equal(input.Primary, saved.Content.Primary);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Api + "memories", input with { Photos = ids.ToArray() }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Api + "memories", input with { Primary = null }, Ct)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedDeletionAndIndependentErasureProtectExistingData(bool personal)
    {
        using var a = FreshClient();
        using var b = FreshClient();
        var first = Address();
        var second = Address();
        await SignedIn(first, a);
        await SignedIn(second, b);
        var person = (await a.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var (space, photo) = await PendingSpace(a, person.Id);
        var pending = (await a.GetFromJsonAsync<SpaceDetails>(Api + "space", Ct))!;
        Assert.False(pending.Active);
        var category = (await a.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.First().Id;
        var item = await Create(a, "memories", new MemoryContent("before", new(2020, 2, 29), [photo.Id], [category]));
        var summary = (await a.GetFromJsonAsync<Application.Journey.JourneyStats>(Api + "journey", Ct))!;
        Assert.True(summary.Days > 0);
        await Create(a, "invitations", new Invite(second));
        var cancelled = new Answer((await app.LastMessage(second)).Split(' ').Last());
        (await a.DeleteAsync(Api + "invitations", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PostAsJsonAsync(Api + "invitations/accept", cancelled, Ct)).StatusCode);
        await Create(a, "invitations", new Invite(second));
        var rejected = new Answer((await app.LastMessage(second)).Split(' ').Last());
        (await b.PostAsJsonAsync(Api + "invitations/reject", rejected, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PostAsJsonAsync(Api + "invitations/accept", rejected, Ct)).StatusCode);
        await Create(a, "invitations", new Invite(second));
        var token = new Answer((await app.LastMessage(second)).Split(' ').Last());
        (await b.PostAsJsonAsync(Api + "invitations/accept", token, Ct)).EnsureSuccessStatusCode();
        var joined = (await b.GetFromJsonAsync<SpaceDetails>(Api + "space", Ct))!;
        Assert.True(joined.Active);
        (await b.GetAsync(Api + "memories/" + item.Id, Ct)).EnsureSuccessStatusCode();
        var notifications = new Preferences("test", "ar", "Asia/Riyadh", false, ["memory", "capsule"]);
        (await b.PutAsJsonAsync(Api + "account", notifications, Ct)).EnsureSuccessStatusCode();
        var other = (await b.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        Assert.Equal("ar", other.Language);
        Assert.Equal("en", (await a.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Language);
        Assert.Contains("rtl", await b.GetStringAsync(Api + "locale", Ct));
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PutAsJsonAsync(Api + "account", notifications with { Muted = ["security"] }, Ct)).StatusCode);
        var localClock = new CalendarClock(new DateTimeOffset(2028, 2, 29, 22, 30, 0, TimeSpan.Zero));
        var reminders = new Infrastructure.Journey.Reminders(db, localClock);
        await reminders.Run(Ct);
        await reminders.Run(Ct);
        foreach (var member in new[] { person.Id, other.Id })
        {
            Assert.Equal(1, await db.Notices.CountAsync(n => n.UserId == member && n.Kind == "date", Ct));
            Assert.Equal(1, await db.Notices.CountAsync(n => n.UserId == member && n.Kind == "rediscovery", Ct));
        }
        Assert.False(Infrastructure.Journey.Reminders.Matches(new DateOnly(2020, 2, 29), new DateOnly(2027, 2, 28)));
        if (personal)
        {
            (await b.PostAsJsonAsync(Api + "account/delete", new Credentials(password), Ct)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Unauthorized, (await b.GetAsync(Api + "account", Ct)).StatusCode);
        }
        else
        {
            var deletion = await Create(a, "deleted", new RemovalInput("space", space.Id, joined.Version));
            var url = Api + "deleted/" + deletion.Id + "/approve?version=" + deletion.Version;
            Assert.Equal(HttpStatusCode.Forbidden, (await a.PostAsync(url, null, Ct)).StatusCode);
            (await b.PostAsync(url, null, Ct)).EnsureSuccessStatusCode();
            Assert.False(await db.Jobs.AnyAsync(j => j.Target == deletion.Id && j.Kind == "purge", Ct));
        }
        Assert.False((await a.GetAsync(Api + "memories/" + item.Id, Ct)).IsSuccessStatusCode);
        Assert.True(await db.Spaces.AnyAsync(s => s.Id == space.Id && s.Restricted, Ct));
        Assert.True(await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(m => m.SpaceId == space.Id && m.Id == item.Id && m.Deleted == null, Ct));
        if (!personal)
        {
            var erase = await db.Jobs.SingleAsync(j => j.SpaceId == space.Id && j.Kind == "erase-space", Ct);
            Assert.True(erase.Due > TimeProvider.System.GetUtcNow().AddDays(29));
            erase.Due = TimeProvider.System.GetUtcNow();
            await db.SaveChangesAsync(Ct);
            await ProcessJobs();
            await db.Entry(erase).ReloadAsync(Ct);
            Assert.True(erase.Done, erase.Failure);
            Assert.False(await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(m => m.SpaceId == space.Id, Ct));
            Assert.False(await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(m => m.SpaceId == space.Id, Ct));
        }
    }

    [Fact]
    public async Task HistoryDeviceAndLogout()
    {
        using var client = FreshClient();
        var (_, pair) = await SignedIn(Address(), client);
        var devices = await client.GetFromJsonAsync<DeviceInfo[]>(Api + "account/sessions", Ct);
        Assert.Equal(pair.SessionId, Assert.Single(devices!).Id);
        Assert.Contains((await client.GetFromJsonAsync<SecurityEvent[]>(Api + "account/history", Ct))!, e => e.Action == "login");
        (await client.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Api + "account", Ct)).StatusCode);
    }
}
