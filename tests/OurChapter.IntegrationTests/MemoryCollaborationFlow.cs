using System.Net;
using System.Net.Http.Json;
using OurChapter.Application;
using OurChapter.Application.Journey;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task PrivateExplorerAndExactCoordinates()
    {
        using var a = FreshClient();
        using var b = FreshClient();
        using var outsider = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        await WithMemory(outsider);
        var invite = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();
        var filter = new Explore("Private", Location: "City", Offset: 48, View: "timeline", Sort: "oldest");
        var saved = await Create(a, "memories/filters", filter);
        var path = Api + "memories/filters/" + saved.Id;
        Assert.Equal(filter, await a.GetFromJsonAsync<Explore>(path, Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path, Ct)).StatusCode);
        var detail = (await a.GetFromJsonAsync<MemoryView>(Api + "memories/" + memory.Id, Ct))!;
        var data = detail.Content with { Latitude = 30, Longitude = 31, Location = null };
        var first = await Create(a, "memories", data with { Title = "Unnamed" });
        var named = await Create(a, "memories", data with { Title = "Named", Location = "City" });
        await Create(a, "memories", data with { Title = "Nearby", Latitude = 30.0000001 });
        var pins = await b.GetFromJsonAsync<Place[]>(Api + "journey/places?pins=true", Ct);
        Assert.Equal(2, Assert.Single(pins!, p => p.Latitude == 30).Count);
        async Task<PinPage> PageFor(HttpClient client, int offset) =>
            (await (await client.PostAsJsonAsync(Api + "journey/pin", new PinSearch(first.Id, Offset: offset), Ct))
                .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<PinPage>(Ct))!;
        Assert.Equal(2, (await PageFor(b, 0)).Items.Count);
        Assert.Single((await PageFor(b, 1)).Items);
        Assert.Empty((await PageFor(outsider, 0)).Items);
        await Create(a, "memories/bulk-operations", new BulkRequest(Guid.NewGuid(), "softDelete", [new(named.Id, 1)]));
        await ProcessJobs();
        var remaining = await PageFor(b, 0);
        Assert.Equal(1, remaining.Total);
        Assert.Equal(first.Id, Assert.Single(remaining.Items).Id);

        using var refreshed = FreshClient();
        var profile = (await a.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        var response = await refreshed.PostAsJsonAsync(Api + "auth/login", new Login(profile.Email, password), Ct);
        var credentials = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AuthPair>(Ct))!;
        refreshed.DefaultRequestHeaders.Authorization = new("Bearer", credentials.AccessToken);
        Assert.Equal(filter, await refreshed.GetFromJsonAsync<Explore>(path, Ct));
        (await refreshed.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(path, Ct)).StatusCode);
        (await a.PostAsync(Api + "auth/logout", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync(path, Ct)).StatusCode);
    }

    [Fact]
    public async Task MemoryCollaboration()
    {
        using var a = FreshClient();
        using var b = FreshClient();
        using var outsider = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        await WithMemory(outsider);
        var invite = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();
        var url = Api + "memories/" + memory.Id;
        var detail = (await a.GetFromJsonAsync<MemoryView>(url, Ct))!;
        var content = detail.Content with { Latitude = 30, Longitude = 31, Location = "City" };
        var edit = url + "?version=" + detail.Version;
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync(edit, content with { Latitude = 91 }, Ct)).StatusCode);
        (await a.PutAsJsonAsync(edit, content, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(30, Assert.Single((await b.GetFromJsonAsync<Place[]>(Api + "journey/places?pins=true", Ct))!).Latitude);
        var favorite = new InteractionInput("memory", memory.Id, "favorite");
        var mine = await Create(a, "interactions", favorite);
        Assert.Equal(mine.Id, (await Create(a, "interactions", favorite)).Id);
        var shared = await Create(b, "interactions", favorite with { Kind = "shared-favorite" });
        var comment = favorite with { Kind = "comment", Body = "First" };
        var root = await Create(a, "interactions", comment);
        var endpoint = Api + "interactions/" + root.Id;
        var change = new CommentEdit(1, "Changed");
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync(endpoint, change, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PutAsJsonAsync(endpoint, change, Ct)).StatusCode);
        (await a.PutAsJsonAsync(endpoint, change, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await a.PutAsJsonAsync(endpoint, change, Ct)).StatusCode);
        var reply = await Create(b, "interactions", comment with { Parent = root.Id, Body = "Reply" });
        (await a.DeleteAsync(endpoint + "?version=2", Ct)).EnsureSuccessStatusCode();
        var rows = (await b.GetFromJsonAsync<InteractionView[]>(Api + "interactions?resource=memory&target=" + memory.Id, Ct))!;
        Assert.Null(Assert.Single(rows, x => x.Id == root.Id).Body);
        Assert.Equal(root.Id, Assert.Single(rows, x => x.Id == reply.Id).Parent);
        var reaction = favorite with { Kind = "reaction", Body = "👍" };
        var first = await Create(a, "interactions", reaction);
        var second = await Create(a, "interactions", reaction with { Version = 1, Body = "👏" });
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync(Api + "interactions", reaction with { Version = 1 }, Ct)).StatusCode);
        var cards = (await b.GetFromJsonAsync<Page<MemoryCard>>(Api + "books/automatic", Ct))!;
        var summary = Assert.Single(cards.Items).Social!;
        Assert.Null(summary.Personal);
        Assert.Equal(shared.Id, summary.Shared);
        Assert.Equal(1, summary.Comments);
        Assert.Equal(1, summary.Reactions["👏"]);
        Assert.Equal(mine.Id, (await a.GetFromJsonAsync<MemoryView>(url, Ct))!.Social!.Personal);
        (await a.DeleteAsync(Api + "interactions/" + second.Id + "?version=2", Ct)).EnsureSuccessStatusCode();
        Assert.Empty((await b.GetFromJsonAsync<MemoryView>(url, Ct))!.Social!.Reactions);
    }

    [Fact]
    public async Task UserAvatarAndCommentMediaCollaboration()
    {
        async Task<Guid> UploadScopedPhoto(HttpClient client, string scope)
        {
            var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAACXBIWXMAAAABAAAAAQBPJcTWAAAAIUlEQVR4nGP8y0AaYCFRPcOoBmIAC1GqkMCoBmIAyaEEAGgAATusqEGCAAAAAElFTkSuQmCC");
            var response = await client.PostAsJsonAsync(Api + "media/uploads", new[] { new Upload(scope, "image/png", bytes.Length) }, Ct);
            var asset = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!.Single();
            var uploadUrl = Api + "media/uploads/" + asset.Id;
            using var payload = new ByteArrayContent(bytes);
            (await client.PutAsync(uploadUrl + "?offset=0", payload, Ct)).EnsureSuccessStatusCode();
            await ProcessJobs();
            Assert.Equal("ready", (await client.GetFromJsonAsync<UploadState>(uploadUrl, Ct))!.State);
            return asset.Id;
        }

        using var a = FreshClient();
        using var b = FreshClient();
        using var outsider = FreshClient();
        var (_, sharedPhoto, memory) = await WithMemory(a);
        var (_, outsiderPhoto, _) = await WithMemory(outsider);
        var invite = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();

        // UX-G12: Per-user personal avatar (distinct from couple space photo), partner authorized, outsider denied.
        var aAvatar = await UploadScopedPhoto(a, "personal");
        var bAvatar = await UploadScopedPhoto(b, "personal");
        (await a.PutAsJsonAsync(Api + "account", new Preferences("Partner A", "en", "UTC", false, AvatarMediaId: aAvatar), Ct)).EnsureSuccessStatusCode();
        (await b.PutAsJsonAsync(Api + "account", new Preferences("Partner B", "ar", "UTC", false, AvatarMediaId: bAvatar), Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await a.PutAsJsonAsync(Api + "account", new Preferences("Partner A", "en", "UTC", false, AvatarMediaId: outsiderPhoto), Ct)).StatusCode);

        // Saving preferences without AvatarMediaId preserves existing avatar.
        (await a.PutAsJsonAsync(Api + "account", new Preferences("Partner A", "ar", "UTC", false), Ct)).EnsureSuccessStatusCode();
        var profileA = (await a.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        Assert.Equal(aAvatar, profileA.AvatarMediaId);
        var profileB = (await b.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        Assert.Equal(bAvatar, profileB.AvatarMediaId);

        // Partner B can read Partner A's personal avatar bytes; outsider gets 404.
        (await b.GetAsync(Api + "media/" + aAvatar + "?size=small", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(Api + "media/" + aAvatar + "?size=small", Ct)).StatusCode);

        // UX-G13: Comments support text+photo and photo-only, validate ready shared photo, and reject empty/outsider photo.
        var commentPhoto = await UploadScopedPhoto(a, "shared");
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync(Api + "interactions", new InteractionInput("memory", memory.Id, "comment", "   "), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.PostAsJsonAsync(Api + "interactions", new InteractionInput("memory", memory.Id, "comment", "hi", MediaId: outsiderPhoto), Ct)).StatusCode);

        var photoOnly = await Create(a, "interactions", new InteractionInput("memory", memory.Id, "comment", null, MediaId: commentPhoto));
        var withTextAndPhoto = await Create(b, "interactions", new InteractionInput("memory", memory.Id, "comment", "Look at this!", Parent: photoOnly.Id, MediaId: sharedPhoto));

        var list = (await b.GetFromJsonAsync<InteractionView[]>(Api + "interactions?resource=memory&target=" + memory.Id, Ct))!;
        var rootView = Assert.Single(list, x => x.Id == photoOnly.Id);
        var replyView = Assert.Single(list, x => x.Id == withTextAndPhoto.Id);
        Assert.Null(rootView.Body);
        Assert.Equal(commentPhoto, rootView.MediaId);
        Assert.Equal(aAvatar, rootView.AuthorAvatarId);
        Assert.Equal("Partner A", rootView.Author);
        Assert.Equal("Look at this!", replyView.Body);
        Assert.Equal(sharedPhoto, replyView.MediaId);
        Assert.Equal(bAvatar, replyView.AuthorAvatarId);
        Assert.Equal("Partner B", replyView.Author);

        // Activity rows include AuthorAvatarId.
        var activities = (await b.GetFromJsonAsync<AuditView[]>(Api + "memories/" + memory.Id + "/activities", Ct))!;
        Assert.Contains(activities, x => x.AuthorAvatarId == aAvatar);

        // Editing a comment can add text, swap media, and clear media.
        (await a.PutAsJsonAsync(Api + "interactions/" + photoOnly.Id, new CommentEdit(1, "Added caption", sharedPhoto), Ct)).EnsureSuccessStatusCode();
        (await a.PutAsJsonAsync(Api + "interactions/" + photoOnly.Id, new CommentEdit(2, "Caption only", ClearMedia: true), Ct)).EnsureSuccessStatusCode();
        var afterEdit = Assert.Single((await b.GetFromJsonAsync<InteractionView[]>(Api + "interactions?resource=memory&target=" + memory.Id, Ct))!, x => x.Id == photoOnly.Id);
        Assert.Equal("Caption only", afterEdit.Body);
        Assert.Null(afterEdit.MediaId);

        // Re-attach photo then soft-delete parent (has reply) -> clears both body and mediaId.
        (await a.PutAsJsonAsync(Api + "interactions/" + photoOnly.Id, new CommentEdit(3, "Restored", commentPhoto), Ct)).EnsureSuccessStatusCode();
        (await a.DeleteAsync(Api + "interactions/" + photoOnly.Id + "?version=4", Ct)).EnsureSuccessStatusCode();
        var afterSoftDelete = Assert.Single((await b.GetFromJsonAsync<InteractionView[]>(Api + "interactions?resource=memory&target=" + memory.Id, Ct))!, x => x.Id == photoOnly.Id);
        Assert.Null(afterSoftDelete.Body);
        Assert.Null(afterSoftDelete.MediaId);

        // Clearing personal avatar removes it from Profile and revokes partner read of personal photo.
        (await a.PutAsJsonAsync(Api + "account", new Preferences("Partner A", "ar", "UTC", false, ClearAvatar: true), Ct)).EnsureSuccessStatusCode();
        Assert.Null((await a.GetFromJsonAsync<Profile>(Api + "account", Ct))!.AvatarMediaId);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(Api + "media/" + aAvatar + "?size=small", Ct)).StatusCode);
    }
}
