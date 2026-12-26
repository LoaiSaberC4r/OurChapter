using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Application.Library;
using OurChapter.Domain;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Infrastructure;
using Microsoft.AspNetCore.Identity;
using OurChapter.Infrastructure.Persistence;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task BackupRestoresAnIsolatedRecoveryBoundary()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("OC_BACKUP_CHECK") == "1", "Requires private SQL exchange mount");
        await using var isolated = new SqlFixture();
        await isolated.InitializeAsync();
        await using var flow = new Flows(isolated);
        await flow.VerifyBackup();
    }
    private async Task VerifyBackup()
    {
        using var c = FreshClient();
        var (space, _, _) = await WithMemory(c);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var user = await db.Members.Where(m => m.SpaceId == space).Select(m => m.UserId).SingleAsync(Ct);
        var url = Api + "admin/backups";
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(url, Ct)).StatusCode);
        db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = user, ClaimType = "permission", ClaimValue = "backup.manage" });
        db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = user, ClaimType = "permission", ClaimValue = "storage.manage" });
        await db.SaveChangesAsync(Ct);
        var inventory = await Create(c, "admin/storage/reconciliation?operation=" + Guid.NewGuid(), new { });
        await ProcessJobs();
        Assert.True(await db.Jobs.AnyAsync(j => j.Id == inventory.Id && j.Done, Ct));
        Assert.True(await db.Artifacts.AnyAsync(a => a.JobId == inventory.Id && a.Variant == "original" && a.Verified != null && a.Fault == null, Ct));
        // Establish a real log chain only in this disposable SQL Server instance.
        await db.Database.ExecuteSqlRawAsync("ALTER DATABASE [OurChapterTests] SET RECOVERY FULL", Ct);
        await db.Database.ExecuteSqlRawAsync("BACKUP DATABASE [OurChapterTests] TO DISK='/oc-exchange/baseline.bak' WITH CHECKSUM", Ct);
        var result = await Create(c, "admin/backups?operation=" + Guid.NewGuid(), new { });
        await ProcessJobs();
        var status = await c.GetFromJsonAsync<BackupStatus>(url + "/" + result.Id, Ct);
        Assert.Equal("completed", status!.State);
        await Create(c, "admin/backups/" + result.Id + "/verify", new { });
        await ProcessJobs();
        status = await c.GetFromJsonAsync<BackupStatus>(url + "/" + result.Id, Ct);
        Assert.True(status!.Verification == "completed", status.VerificationFailure ?? status.Verification);
        Assert.NotNull(status.Verified);
        var point = await db.Database.SqlQueryRaw<DateTimeOffset>("SELECT SYSDATETIMEOFFSET() AS Value").SingleAsync(Ct);
        var until = Uri.EscapeDataString(point.ToString("O"));
        await Create(c, $"admin/backups/{result.Id}/verify?until={until}", new { });
        await ProcessJobs();
        status = await c.GetFromJsonAsync<BackupStatus>(url + "/" + result.Id, Ct);
        Assert.Equal(point, status!.RestoreAt);
        Assert.True(status.Verification == "completed", status.VerificationFailure ?? status.Verification);
        Assert.False(await db.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM sys.databases WHERE name LIKE 'OurChapterCheck[_]%'").AnyAsync(Ct));
    }

    [Fact]
    public async Task OwnerCanWithdrawAReferencedPhotoIndependently()
    {
        using var client = FreshClient();
        var (_, photo, memory) = await WithMemory(client);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var asset = await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).SingleAsync(a => a.Id == photo, Ct);
        var claim = await Create(client, "privacy", new PrivacyInput("media", photo, asset.Version));
        Assert.False((await client.GetAsync(Api + "memories/" + memory.Id, Ct)).IsSuccessStatusCode);
        await ProcessJobs();
        var result = await client.GetFromJsonAsync<PrivacyResult>(Api + "privacy/" + claim.Id, Ct);
        Assert.Equal("withdrawn", result!.State);
        await db.Entry(asset).ReloadAsync(Ct);
        Assert.Equal("withdrawn", asset.State);
        Assert.Null(asset.Metadata);
        Assert.False(await db.Artifacts.AnyAsync(a => a.Target == photo, Ct));
    }

    [Fact]
    public async Task ErasureWithdrawsAccessAndRetiresPrivateIdentity()
    {
        using var c = FreshClient();
        var (space, _, memory) = await WithMemory(c);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var user = await db.Members.Where(m => m.SpaceId == space).Select(m => m.UserId).SingleAsync(Ct);
        (await c.PostAsJsonAsync(Api + "account/delete", new Application.Accounts.Credentials(password), Ct)).EnsureSuccessStatusCode();
        // Simulate exhausted attempts while both the account and space are restricted.
        var cleanup = await db.Jobs.SingleAsync(j => j.Kind == "erase-account" && j.UserId == user, Ct);
        cleanup.Started = TimeProvider.System.GetUtcNow();
        cleanup.Failed = true;
        cleanup.Attempts = cleanup.MaxAttempts;
        await db.SaveChangesAsync(Ct);
        using var operatorClient = FreshClient();
        await SignedIn(Address(), operatorClient);
        var admin = (await operatorClient.GetFromJsonAsync<Application.Accounts.Profile>(Api + "account", Ct))!.Id;
        var retry = Api + $"admin/jobs/{cleanup.Id}/retry";
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorClient.PostAsync(retry, null, Ct)).StatusCode);
        db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = admin, ClaimType = "permission", ClaimValue = "jobs.retry" });
        await db.SaveChangesAsync(Ct);
        (await operatorClient.PostAsync(retry, null, Ct)).EnsureSuccessStatusCode();
        await ProcessJobs();
        var retired = await db.Users.SingleAsync(x => x.Id == user, Ct);
        Assert.Null(retired.Email);
        Assert.Null(retired.PasswordHash);
        Assert.True(retired.ErasureRequested);
        Assert.False(await db.Sessions.AnyAsync(x => x.UserId == user, Ct));
        Assert.True(await db.Spaces.AnyAsync(x => x.Id == space && x.Restricted, Ct));
        Assert.True(await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.SpaceId == space && x.Id == memory.Id, Ct));
    }

    [Fact]
    public async Task ExportArchiveReimportsThroughValidationAndDerivativePipeline()
    {
        using var from = FreshClient();
        using var to = FreshClient();
        var (_, photo, original) = await WithMemory(from);
        var (_, _, target) = await WithMemory(to);
        if (Environment.GetEnvironmentVariable("OC_MEDIA_FIXTURES") is string fixtures &&
            File.Exists(Path.Combine(fixtures, "print", "00.jpg")))
            photo = await UploadBytes(from, await File.ReadAllBytesAsync(Path.Combine(fixtures, "print", "00.jpg"), Ct), "image/jpeg");
        var recording = Recording(1);
        var voice = await UploadBytes(from, recording, "audio/wav", true);
        await ProcessJobs();
        var source = (await from.GetFromJsonAsync<MemoryView>(Api + $"memories/{original.Id}", Ct))!;
        (await from.PutAsJsonAsync(Api + $"memories/{original.Id}?version={source.Version}",
            source.Content with { Photos = [photo], Primary = photo, Extras = [voice] }, Ct)).EnsureSuccessStatusCode();
        var category = (await to.GetFromJsonAsync<MemoryView>(Api + "memories/" + target.Id, Ct))!.Content.Categories.Single();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var export = await Create(from, "exports", new Application.Publishing.OutputRequest(Guid.NewGuid(), "memory", original.Id));
        await ProcessJobs();
        var archive = await from.GetByteArrayAsync(Api + $"exports/{export.Id}/download", Ct);
        var exportMs = elapsed.ElapsedMilliseconds;
        elapsed.Restart();
        using var content = new ByteArrayContent(archive);
        content.Headers.ContentType = new("application/zip");
        var start = await to.PostAsync(Api + "imports?format=zip&operation=" + Guid.NewGuid(), content, Ct);
        var previewId = (await start.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Receipt>(Ct))!.Id;
        var preview = (await to.GetFromJsonAsync<ImportPreview>(Api + $"imports/{previewId}/preview", Ct))!;
        Assert.Single(preview.Media, f => f.Key == photo);
        Assert.Single(preview.Media, f => f.Key == voice);
        var entry = Assert.Single(preview.Memories);
        var confirmation = new ConfirmImport(previewId, Guid.NewGuid(), preview.Version, new() { [entry.Content.Categories.Single()] = category },
            [new(entry.Id)], true);
        var import = await Create(to, $"imports/{previewId}/confirm", confirmation);
        await ProcessJobs();
        var status = (await to.GetFromJsonAsync<WorkStatus>(Api + $"imports/{import.Id}", Ct))!;
        if (status.Processed == 0)
        {
            await Task.Delay(2200, Ct);
            await ProcessJobs();
        }
        var outcome = Assert.Single((await to.GetFromJsonAsync<ItemResult[]>(Api + $"imports/{import.Id}/items", Ct))!);
        Assert.Equal("succeeded", outcome.Outcome);
        var view = (await to.GetFromJsonAsync<MemoryView>(Api + "memories/" + outcome.Result, Ct))!;
        var importedPhoto = view.Content.Photos.Single();
        var importedVoice = Assert.Single(view.Content.Extras!);
        Assert.Contains((await to.GetFromJsonAsync<AssetInfo[]>(Api + "media", Ct))!, a => a.Id == importedVoice && a.Voice);
        Assert.Equal(recording, await to.GetByteArrayAsync(Api + $"media/{importedVoice}?original=true", Ct));
        Assert.NotEqual(photo, importedPhoto);
        if (Environment.GetEnvironmentVariable("OC_REPORT_DIR") is string report)
            await File.WriteAllTextAsync(Path.Combine(report, "archive.log"), $"Export {exportMs} ms, preview through import {elapsed.ElapsedMilliseconds} ms, ZIP {archive.Length} bytes", Ct);
        Assert.Equal(await from.GetByteArrayAsync(Api + "media/" + photo, Ct), await to.GetByteArrayAsync(Api + "media/" + importedPhoto, Ct));
        var metadata = (await to.GetFromJsonAsync<MediaView>(Api + $"media/{importedPhoto}/metadata", Ct))!;
        Assert.NotNull(metadata.Extracted);
        await Create(to, $"media/{importedPhoto}/regenerate-derivatives?version={metadata.Version}&operation={Guid.NewGuid()}", new { });
        await ProcessJobs();
        var refreshed = (await to.GetFromJsonAsync<MediaView>(Api + $"media/{importedPhoto}/metadata", Ct))!;
        Assert.Equal(metadata.Version + 1, refreshed.Version);
        Assert.NotEmpty(await to.GetByteArrayAsync(Api + $"media/{importedPhoto}?size=preview", Ct));
    }

    [Fact]
    public async Task ImportRejectsTraversalAndPersistsConfirmedItemsOnce()
    {
        using var c = FreshClient();
        var (_, photo, memory) = await WithMemory(c);
        var view = (await c.GetFromJsonAsync<MemoryView>(Api + "memories/" + memory.Id, Ct))!;
        var category = view.Content.Categories[0];
        using var source = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(source, System.IO.Compression.ZipArchiveMode.Create, true))
            archive.CreateEntry("../escape.json");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync(Api + $"imports?format=zip&operation={Guid.NewGuid()}",
            new ByteArrayContent(source.ToArray()), Ct)).StatusCode);
        var input = new ImportEntry(Guid.NewGuid(), new("Imported", new(2021, 1, 1), [photo], [category]));
        var other = new ImportEntry(Guid.NewGuid(), new("Second", new(2021, 2, 1), [photo], [category]));
        var request = await Create(c, $"imports?format=json&operation={Guid.NewGuid()}", new { schema = 1, memories = new[] { input, other } });
        var preview = (await c.GetFromJsonAsync<ImportPreview>(Api + $"imports/{request.Id}/preview", Ct))!;
        var confirmation = new ConfirmImport(request.Id, Guid.NewGuid(), preview.Version, new() { [category] = category }, [new(input.Id), new(other.Id)], true);
        var path = $"imports/{request.Id}/confirm";
        var job = await Create(c, path, confirmation);
        await ProcessJobs();
        Assert.Equal(job, await Create(c, path, confirmation));
        var results = (await c.GetFromJsonAsync<ItemResult[]>(Api + $"imports/{job.Id}/items", Ct))!;
        var result = Assert.Single(results, i => i.Source == input.Id);
        Assert.All(results, item => Assert.Equal("succeeded", item.Outcome));
        var address = Api + "memories/" + Assert.Single(results, i => i.Source == other.Id).Result;
        var edited = (await c.GetFromJsonAsync<MemoryView>(address, Ct))!;
        (await c.PutAsJsonAsync(address + "?version=" + edited.Version, edited.Content with { Title = "Keep" }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal("Imported", (await c.GetFromJsonAsync<MemoryView>(Api + "memories/" + result.Result, Ct))!.Content.Title);
        var reverse = await Create(c, $"imports/{job.Id}/reverse?operation={Guid.NewGuid()}", new { });
        await ProcessJobs();
        var status = (await c.GetFromJsonAsync<WorkStatus>(Api + "imports/reversals/" + reverse.Id, Ct))!;
        Assert.Equal(2, status.Processed);
        Assert.Equal(1, status.Succeeded);
        Assert.Equal("Keep", (await c.GetFromJsonAsync<MemoryView>(address, Ct))!.Content.Title);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(Api + "memories/" + result.Result, Ct)).StatusCode);
        Assert.Equal(view.Id, (await c.GetFromJsonAsync<MemoryView>(Api + "memories/" + memory.Id, Ct))!.Id);
    }

    [Fact]
    public async Task SharedMultimediaSurvivesStudioAndAuthorizedPrint()
    {
        var root = Environment.GetEnvironmentVariable("OC_MEDIA_FIXTURES");
        Assert.SkipWhen(root == null || Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires media fixtures and browser");
        using var c = FreshClient();
        var (space, photo, memory) = await WithMemory(c);
        var files = new[] { ("track.mp3", "audio/mpeg"), ("track.wav", "audio/wav"), ("photo.mp4", "video/mp4"), ("note.pdf", "application/pdf") };
        var uploads = files.Select(f => new Upload("shared", f.Item2, new FileInfo(Path.Combine(root!, f.Item1)).Length, f.Item2 == "audio/wav")).ToArray();
        var url = Api + "media/uploads";
        var batch = (await (await c.PostAsJsonAsync(url, uploads, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!;
        for (int i = 0; i < batch.Length; i++)
        {
            using var file = new StreamContent(File.OpenRead(Path.Combine(root!, files[i].Item1)));
            (await c.PutAsync(url + "/" + batch[i].Id + "?offset=0", file, Ct)).EnsureSuccessStatusCode();
        }
        await ProcessJobs();
        var address = Api + "memories/" + memory.Id;
        var previous = (await c.GetFromJsonAsync<MemoryView>(address, Ct))!;
        var revised = previous.Content with { Extras = batch.Select(a => a.Id).ToArray(), Location = "القاهرة",
            Links = ["https://example.test/watch"], Description = "Our story حكايتنا", Tags = ["رحلة"] };
        (await c.PutAsJsonAsync(address + "?version=" + previous.Version, revised, Ct)).EnsureSuccessStatusCode();
        var saved = (await c.GetFromJsonAsync<MemoryView>(address, Ct))!.Content;
        Assert.Equal(revised.Extras, saved.Extras);
        Assert.Equal(revised.Links, saved.Links);
        var page = new Canvas(Guid.NewGuid(), 800, 1000, [
            new(Guid.NewGuid(), "photo", 50, 25, 350, 300, 1, Media: photo),
            new(Guid.NewGuid(), "video", 400, 25, 350, 300, 2, Media: batch[2].Id),
            new(Guid.NewGuid(), "audio", 50, 350, 125, 80, 3, Media: batch[0].Id, Loop: true, Volume: 0.5, ContinueAcrossPages: true, PrintFallback: "Music"),
            new(Guid.NewGuid(), "audio", 200, 350, 125, 80, 4, Media: batch[1].Id, PrintFallback: "Voice"),
            new(Guid.NewGuid(), "note", 50, 500, 400, 100, 5, Text: "HiddenNote"),
            new(Guid.NewGuid(), "text", 50, 625, 700, 150, 6, Text: revised.Description, Rotation: 3, Bold: true, Alignment: "center", Color: "#004488"),
            new(Guid.NewGuid(), "sticker", 50, 800, 100, 100, 7, Animation: "pulse", Icon: "★")
        ], Chapter: "البداية", Background: "#EEEEEE", Transition: "fade", Audio: batch[1].Id);
        var design = new Design("Journey", [page], photo, Soundtrack: batch[0].Id, Description: "Photos", Dedication: "For us", Language: "mixed");
        var book = await Create(c, "books", new NewBook(Guid.NewGuid(), design));
        foreach (var target in new Application.Publishing.ReferenceRequest[]
        {
            new(batch[0].Id, "media"), new(batch[1].Id, "media"), new(batch[2].Id, "media"),
            new(memory.Id, "memory"), new(book.Id, "book"), new(space, "gallery"),
            new(Guid.Empty, "external", Destination: "https://example.test/album")
        })
        {
            var code = await Create(c, "qr", target);
            var urlQr = Api + $"qr/{code.Id}";
            var resolved = await c.GetFromJsonAsync<Application.Publishing.TargetInfo>(urlQr, Ct);
            Assert.Equal(new Application.Publishing.TargetInfo(target.Target, target.Kind, target.Destination), resolved);
            Assert.NotEmpty(await c.GetByteArrayAsync(urlQr + "/image", Ct));
            (await c.DeleteAsync(urlQr, Ct)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(urlQr, Ct)).StatusCode);
        }
        var stored = (await c.GetFromJsonAsync<BookView>(Api + "books/" + book.Id, Ct))!;
        Assert.Equal(design.Snapshot(), stored.Design.Snapshot());
        var controls = await c.GetFromJsonAsync<System.Text.Json.JsonElement>(Api + "books/playback", Ct);
        Assert.True(controls.GetProperty("exclusiveAudio").GetBoolean() && controls.GetProperty("requiresGesture").GetBoolean());
        var print = await Create(c, "exports", new Application.Publishing.OutputRequest(Guid.NewGuid(), "pdf", book.Id,
            new Application.Publishing.PrintSettings(HighQuality: true)));
        await ProcessJobs();
        var bytes = await c.GetByteArrayAsync(Api + "exports/" + print.Id + "/download", Ct);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        var rendered = pdf.GetPage(1).Text;
        Assert.Contains("Music", rendered);
        Assert.Contains("Voice", rendered);
        Assert.DoesNotContain("HiddenNote", rendered);
    }

    [Fact]
    public async Task GenerationRechecksSourceVersionsAndAcceptsOnce()
    {
        using var c = FreshClient();
        var (_, _, memory) = await WithMemory(c);
        var generate = new Generate(Guid.NewGuid(), "Journey", "selectedMemories", [memory.Id], Styles: ["balanced", "compact"]);
        const string path = "books/generation/jobs";
        var id = (await Create(c, path, generate)).Id;
        var stale = (await Create(c, path, generate with { Operation = Guid.NewGuid() })).Id;
        await ProcessJobs();
        var proposals = (await c.GetFromJsonAsync<Proposals>($"{Api}{path}/{id}/proposals", Ct))!;
        Assert.Equal(2, proposals.Choices.Length);
        var decision = new { Operation = Guid.NewGuid(), Index = 1 };
        var book = await Create(c, $"{path}/{id}/accept", decision);
        Assert.Equal(book, await Create(c, $"{path}/{id}/accept", decision));
        var address = Api + "memories/" + memory.Id;
        var old = (await c.GetFromJsonAsync<MemoryView>(address, Ct))!;
        (await c.PutAsJsonAsync(address + "?version=1", old.Content with { Title = "changed" }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"{Api}{path}/{stale}/accept", new { Operation = Guid.NewGuid(), Index = 0 }, Ct)).StatusCode);
        var view = (await c.GetFromJsonAsync<BookView>(Api + "books/" + book.Id, Ct))!;
        Assert.Contains(view.Design.Pages[1].Elements, e => e.Text == "before");
    }

    [Fact]
    public async Task TagRacePreservesAssociationsAcrossDeletionAndRestore()
    {
        using var c = FreshClient();
        var (_, photo, original) = await WithMemory(c);
        var prior = (await c.GetFromJsonAsync<MemoryView>(Api + "memories/" + original.Id, Ct))!;
        var content = prior.Content with { Photos = [photo], Tags = ["Source", "Target"] };
        var live = await Create(c, "memories", content);
        var hidden = await Create(c, "memories", content with { Title = "HiddenRecord" });
        var removal = await Create(c, "deleted", new RemovalInput("memory", hidden.Id, hidden.Version));
        var tags = (await c.GetFromJsonAsync<TagView[]>(Api + "tags", Ct))!;
        var source = tags.Single(t => t.Name == "Source");
        var target = tags.Single(t => t.Name == "Target");
        var url = Api + "tags/" + source.Id;
        Task<HttpResponseMessage> Merge(int version) => c.PostAsJsonAsync(url + "/merge",
            new { Version = version, Target = target.Id, TargetVersion = target.Version }, Ct);
        var race = await Task.WhenAll(c.PutAsJsonAsync(url, new { Name = "Next", source.Version }, Ct), Merge(source.Version));
        Assert.Single(race, r => r.IsSuccessStatusCode);
        Assert.Single(race, r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound);
        if (race[0].IsSuccessStatusCode) (await Merge(source.Version + 1)).EnsureSuccessStatusCode();
        Assert.Empty((await c.GetFromJsonAsync<SearchHit[]>(Api + "search?q=hiddenrecord", Ct))!);
        (await c.PostAsync(Api + $"deleted/{removal.Id}/restore?version={removal.Version}", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(hidden.Id, Assert.Single((await c.GetFromJsonAsync<SearchHit[]>(Api + "search?q=hiddenrecord", Ct))!).Id);
        foreach (var id in new[] { live.Id, hidden.Id })
            Assert.Equal("Target", Assert.Single((await c.GetFromJsonAsync<MemoryView>(Api + "memories/" + id, Ct))!.Content.Tags!));
        Assert.Equal(2, Assert.Single((await c.GetFromJsonAsync<TagView[]>(Api + "tags", Ct))!).Uses);
    }

    [Fact]
    public async Task BulkPreservesIndependentOutcomesAndSearchBoundaries()
    {
        using var client = FreshClient();
        using var outsider = FreshClient();
        var (_, _, original) = await WithMemory(client);
        await WithMemory(outsider);
        var duplicate = Api + "memories/" + original.Id + "/duplicate";
        var copy = new { Operation = Guid.NewGuid(), Version = 1, Title = "أَجمل  Day" };
        var saved = await client.PostAsJsonAsync(duplicate, copy, Ct);
        var second = (await saved.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Receipt>(Ct))!;
        Assert.Equal(second, await (await client.PostAsJsonAsync(duplicate, copy, Ct)).Content.ReadFromJsonAsync<Receipt>(Ct));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(duplicate, copy with { Title = "other" }, Ct)).StatusCode);
        var input = new BulkRequest(Guid.NewGuid(), "addTags", [new(second.Id, 1), new(original.Id, 99), new(Guid.NewGuid(), 1)], Tags: ["أَمل", "امل"]);
        var request = await Create(client, "memories/bulk-operations", input);
        var history = Api + "memories/bulk-operations?restore=false";
        Assert.Contains(request.Id, (await client.GetFromJsonAsync<Guid[]>(history, Ct))!);
        Assert.DoesNotContain(request.Id, (await outsider.GetFromJsonAsync<Guid[]>(history, Ct))!);
        await ProcessJobs();
        var path = Api + "memories/bulk-operations/" + request.Id;
        var result = await client.GetFromJsonAsync<WorkStatus>(path, Ct);
        Assert.Equal(1, result!.Succeeded);
        Assert.Equal(3, result.Processed);
        Assert.Contains(request.Id, (await client.GetFromJsonAsync<Guid[]>(history, Ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path, Ct)).StatusCode);
        var usage = await client.GetFromJsonAsync<StorageUsage>(Api + "storage/usage", Ct);
        Assert.Equal(usage!.Originals * 2, usage.Referenced);
        Assert.NotEmpty((await client.GetFromJsonAsync<Match[]>(Api + "memories/" + second.Id + "/duplicate-suggestions", Ct))!);
        var tag = Assert.Single((await client.GetFromJsonAsync<TagView[]>(Api + "tags", Ct))!);
        Assert.Equal(1, tag.Uses);
        (await client.PutAsJsonAsync(Api + "tags/" + tag.Id, new { Name = "Weekend", tag.Version }, Ct)).EnsureSuccessStatusCode();
        var updated = await client.GetFromJsonAsync<MemoryView>(Api + "memories/" + second.Id, Ct);
        Assert.Equal("Weekend", Assert.Single(updated!.Content.Tags!));
        var search = Api + "search?q=" + Uri.EscapeDataString("اجمل day");
        Assert.Equal(second.Id, Assert.Single((await client.GetFromJsonAsync<SearchHit[]>(search, Ct))!).Id);
        Assert.Empty((await outsider.GetFromJsonAsync<SearchHit[]>(search, Ct))!);
        var view = await client.GetFromJsonAsync<Page<MemoryCard>>(Api + "memories?tags=" + tag.Id, Ct);
        Assert.Equal(second.Id, Assert.Single(view!.Items).Id);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var memory = await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).SingleAsync(m => m.Id == second.Id, Ct);
        var rebuild = $"admin/search/rebuild?space={memory.SpaceId}&operation={Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsync(Api + rebuild, null, Ct)).StatusCode);
        db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = memory.Creator!.Value, ClaimType = "permission", ClaimValue = "search.manage" });
        await db.SaveChangesAsync(Ct);
        var page = new Canvas(Guid.NewGuid(), 500, 500, [
            new(Guid.NewGuid(), "text", 0, 0, 400, 100, 1, Text: "OldSnapshot"),
            new(Guid.NewGuid(), "note", 0, 100, 400, 100, 2, Text: "HiddenNote")]);
        var book = await Create(client, "books", new NewBook(Guid.NewGuid(), new("Library", [page])));
        async Task<SearchHit[]> Hits(string q) => (await client.GetFromJsonAsync<SearchHit[]>(Api + "search?q=" + q, Ct))!;
        Assert.Equal(page.Id, Assert.Single(await Hits("OldSnapshot")).Id);
        Assert.Empty(await Hits("HiddenNote"));
        var revised = page with { Elements = [page.Elements[0] with { Text = "ActiveSnapshot" }] };
        var edit = new BookEdit(Guid.NewGuid(), book.Version, new("Library", [revised]));
        var repair = await Create(client, rebuild, new { });
        var save = client.PutAsJsonAsync(Api + $"books/{book.Id}/canvas", edit, Ct);
        await Task.WhenAll(save, ProcessJobs());
        (await save).EnsureSuccessStatusCode();
        Assert.Empty(await Hits("OldSnapshot"));
        Assert.Equal(page.Id, Assert.Single(await Hits("ActiveSnapshot")).Id);
        Assert.Empty((await outsider.GetFromJsonAsync<SearchHit[]>(Api + "search?q=ActiveSnapshot", Ct))!);
        var removed = await Create(client, "deleted", new RemovalInput("book", book.Id, book.Version + 1));
        Assert.Empty(await Hits("ActiveSnapshot"));
        (await client.PostAsync(Api + $"deleted/{removed.Id}/restore?version={removed.Version}", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(page.Id, Assert.Single(await Hits("ActiveSnapshot")).Id);
        Assert.True(await db.Jobs.AnyAsync(j => j.Id == repair.Id && j.Done, Ct));
        Assert.Equal(second.Id, Assert.Single((await client.GetFromJsonAsync<SearchHit[]>(search, Ct))!).Id);
        var fullText = await db.Database.SqlQueryRaw<int>("SELECT FULLTEXTSERVICEPROPERTY('IsFullTextInstalled') AS Value").SingleAsync(Ct);
        TestContext.Current.SendDiagnosticMessage("SQL Server Full Text installed = " + fullText);
    }
}
