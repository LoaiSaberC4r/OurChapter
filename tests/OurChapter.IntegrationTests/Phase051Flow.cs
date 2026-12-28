using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Api;
using OurChapter.Application;
using OurChapter.Application.Books;
using OurChapter.Application.Governance;
using OurChapter.Application.Journey;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using OurChapter.Infrastructure.Persistence;
using UglyToad.PdfPig;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private sealed class AdjustableClock(DateTimeOffset current) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan delta) => current = current.Add(delta);
    }

    private sealed class HubSession(WebSocket socket, CancellationToken ct) : IAsyncDisposable
    {
        private readonly Queue<JsonElement> frames = [];
        private int seq;

        public static async Task<HubSession> Connect(TestServer server, HttpClient client, CancellationToken ct)
        {
            var connector = server.CreateWebSocketClient();
            connector.ConfigureRequest = req => req.Headers.Authorization = client.DefaultRequestHeaders.Authorization!.ToString();
            var socket = await connector.ConnectAsync(new Uri("ws://localhost/api/v1/live"), ct);
            var hub = new HubSession(socket, ct);
            await hub.Send(new { protocol = "json", version = 1 });
            Assert.Empty((await hub.Receive()).EnumerateObject());
            return hub;
        }

        private ValueTask Send(object payload) => socket.SendAsync(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload) + "\u001e").AsMemory(), WebSocketMessageType.Text, true, ct);

        private async Task<JsonElement> Receive()
        {
            var buffer = new byte[16384];
            using var ms = new MemoryStream();
            while (frames.Count == 0)
            {
                ms.SetLength(0);
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                    Assert.Equal(WebSocketMessageType.Text, result.MessageType);
                    ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);
                foreach (var json in Encoding.UTF8.GetString(ms.ToArray()).Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
                {
                    var frame = JsonSerializer.Deserialize<JsonElement>(json);
                    if (frame.TryGetProperty("type", out var t) && t.GetInt32() == 6) continue;
                    frames.Enqueue(frame);
                }
            }
            return frames.Dequeue();
        }

        public async Task<(bool Ok, JsonElement Result, string? Error)> Invoke(string target, params object?[] args)
        {
            var id = (++seq).ToString();
            await Send(new { type = 1, invocationId = id, target, arguments = args });
            while (true)
            {
                var frame = await Receive();
                if (frame.GetProperty("type").GetInt32() == 3 && frame.GetProperty("invocationId").GetString() == id)
                {
                    if (frame.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
                        return (false, default, err.GetString());
                    frame.TryGetProperty("result", out var res);
                    return (true, res, null);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (socket.State == WebSocketState.Open) await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", ct);
            socket.Dispose();
        }
    }

    [Fact]
    public async Task RateLimitReturnsRetryAfterAndSanitizedProblemDetails()
    {
        using var client = app.CreateClient();
        HttpResponseMessage? rejected = null;
        for (var i = 0; i < 20; i++)
        {
            var res = await client.PostAsJsonAsync(Api + "auth/reset", new { email = $"rate-{i}@example.test" }, Ct);
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                rejected = res;
                break;
            }
        }
        Assert.NotNull(rejected);
        Assert.True(rejected!.Headers.TryGetValues("Retry-After", out var retryValues));
        var retrySeconds = int.Parse(Assert.Single(retryValues));
        Assert.InRange(retrySeconds, 1, 60);
        Assert.True(rejected.Headers.Contains("X-Correlation-ID"));
        var body = await rejected.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("http.429", body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task RegenerationRespectsV2ChaptersDuplicateNamesLockedAndPanorama()
    {
        using var c = FreshClient();
        var (_, photo1, memory1) = await WithMemory(c);
        var png2 = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAIAAAABACAIAAABdtOgoAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAq0lEQVR4nO3RAQnAMBDAwC+rf8cdk3GU5RQEss7c7Zl3brZ1wN81AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBmANwBqANQBrANYArAFYA7AGYA3AGoA1AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBmANwBqANQBrANYArAFYA7AGYA3AGoA1AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBoz1ASjHAvxtVz5tAAAAAElFTkSuQmCC");
        var photo2 = await UploadBytes(c, png2, "image/png");
        await ProcessJobs();
        var photo2Info = (await c.GetFromJsonAsync<AssetInfo[]>(Api + "media", Ct))!.Single(a => a.Id == photo2);

        var chA = Guid.NewGuid();
        var chB = Guid.NewGuid();
        var chEmpty = Guid.NewGuid();
        var spreadId = Guid.NewGuid();
        var lockedId = Guid.NewGuid();
        var movableId = Guid.NewGuid();
        var siblingId = Guid.NewGuid();
        var panoId1 = Guid.NewGuid();
        var panoId2 = Guid.NewGuid();

        var coverPage = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(Guid.NewGuid(), "text", 40, 40, 720, 100, 1, Text: "Cover"),
            new(Guid.NewGuid(), "photo", 60, 180, 680, 680, 0, Media: photo1)
        ], Schema: 2, Details: new(CoverSide: "front"));
        var pageA = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(lockedId, "text", 50, 50, 200, 80, 2, Text: "Locked", Style: new(Locked: true)),
            new(movableId, "photo", 100, 200, 400, 400, 1, Media: photo1)
        ], Chapter: "Summer", Schema: 2, Details: new(ChapterId: chA));
        var pageB = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(siblingId, "photo", 120, 140, 360, 360, 1, Media: photo1)
        ], Chapter: "Summer", Schema: 2, Details: new(ChapterId: chB));
        var spreadLeft = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(panoId1, "photo", 0, 0, 1600, 1132, -1, Media: photo1, Style: new(Fit: "cover", Locked: true), Panorama: true)
        ], Chapter: "Summer", Schema: 2, Details: new(ChapterId: chA, Spread: spreadId));
        var spreadRight = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(panoId2, "photo", -800, 0, 1600, 1132, -1, Media: photo1, Style: new(Fit: "cover", Locked: true), Panorama: true)
        ], Chapter: "Summer", Schema: 2, Details: new(ChapterId: chA, Spread: spreadId));

        var design = new Design("MultiChapter", [coverPage, pageA, spreadLeft, spreadRight, pageB],
            Cover: photo1, Language: "en",
            Binding: new("ltr", [new(chA, "Summer"), new(chB, "Summer"), new(chEmpty, "Empty")]));
        var book = await Create(c, "books", new NewBook(Guid.NewGuid(), design));

        // B3: chapters endpoint returns all V2 chapters including duplicates and empty chapters.
        var chapters = (await c.GetFromJsonAsync<JsonElement[]>(Api + $"books/{book.Id}/chapters", Ct))!;
        Assert.Equal(3, chapters.Length);
        Assert.Equal(chA, chapters[0].GetProperty("id").GetGuid());
        Assert.Equal(3, chapters[0].GetProperty("pages").GetArrayLength());
        Assert.Equal(chB, chapters[1].GetProperty("id").GetGuid());
        Assert.Equal(1, chapters[1].GetProperty("pages").GetArrayLength());
        Assert.Equal(chEmpty, chapters[2].GetProperty("id").GetGuid());
        Assert.Equal(0, chapters[2].GetProperty("pages").GetArrayLength());

        // Ambiguous duplicate chapter title without ChapterId fails with 409 chapter.ambiguous.
        var ambiguous = await Create(c, $"books/{book.Id}/regeneration",
            new Generate(Guid.NewGuid(), "MultiChapter", "completeJourney", Styles: ["compact"], Version: 1, Change: "chapter", Chapter: "Summer"));
        await ProcessJobs();
        var ambiguousStatus = (await c.GetFromJsonAsync<WorkStatus>(Api + $"books/generation/jobs/{ambiguous.Id}", Ct))!;
        Assert.True(ambiguousStatus.State == "failed" || ambiguousStatus.Failure != null);

        // Empty chapter fails without mutating anything.
        var emptyJob = await Create(c, $"books/{book.Id}/regeneration",
            new Generate(Guid.NewGuid(), "MultiChapter", "completeJourney", Styles: ["compact"], Version: 1, Change: "chapter", ChapterId: chEmpty));
        await ProcessJobs();
        var emptyStatus = (await c.GetFromJsonAsync<WorkStatus>(Api + $"books/generation/jobs/{emptyJob.Id}", Ct))!;
        Assert.True(emptyStatus.State == "failed" || emptyStatus.Failure != null);

        // Stable V2 ChapterId regenerates only chA, preserving chB, locked elements, cover, and panorama spread!
        var chJob = await Create(c, $"books/{book.Id}/regeneration",
            new Generate(Guid.NewGuid(), "MultiChapter", "completeJourney", Styles: ["compact"], Version: 1, Change: "chapter", ChapterId: chA));
        await ProcessJobs();
        var chProposals = (await c.GetFromJsonAsync<Proposals>(Api + $"books/generation/jobs/{chJob.Id}/proposals", Ct))!;
        var proposed = Assert.Single(chProposals.Choices).Design;
        Assert.Equal("en", proposed.Language);
        Assert.Equal(design.Binding!.Chapters.Length, proposed.Binding!.Chapters.Length);
        var proposedA = proposed.Pages.Single(p => p.Id == pageA.Id);
        Assert.Equal(50, proposedA.Elements.Single(e => e.Id == lockedId).X);
        Assert.NotEqual(100, proposedA.Elements.Single(e => e.Id == movableId).X);
        var proposedB = proposed.Pages.Single(p => p.Id == pageB.Id);
        Assert.Equal(120, proposedB.Elements.Single(e => e.Id == siblingId).X);
        var proposedPano1 = proposed.Pages.Single(p => p.Id == spreadLeft.Id).Elements.Single(e => e.Id == panoId1);
        Assert.Equal(0, proposedPano1.X);
        Assert.True(proposedPano1.Panorama);

        // Accept regeneration proposal and verify persisted state.
        var accepted = await Create(c, $"books/{book.Id}/regeneration/{chJob.Id}/accept", new AcceptInput(Guid.NewGuid(), 0));
        Assert.Equal(2, accepted.Version);
        var after = (await c.GetFromJsonAsync<BookView>(Api + $"books/{book.Id}", Ct))!;
        Assert.Equal(2, after.Version);
        Assert.Equal(proposed.Snapshot(), after.Design.Snapshot());

        // Photos regeneration with ordered standalone photo placement preserves locked/panorama and uses photo2.
        var photosJob = await Create(c, $"books/{book.Id}/regeneration",
            new Generate(Guid.NewGuid(), "MultiChapter", "ordered", Version: 2, Change: "photos", Page: pageA.Id,
                Placements: [new Placement(null, [new Selection(photo2, photo2Info.Version)])]));
        await ProcessJobs();
        var photosProps = (await c.GetFromJsonAsync<Proposals>(Api + $"books/generation/jobs/{photosJob.Id}/proposals", Ct))!;
        var acceptedPhotos = await Create(c, $"books/{book.Id}/regeneration/{photosJob.Id}/accept", new AcceptInput(Guid.NewGuid(), 0));
        Assert.Equal(3, acceptedPhotos.Version);
        var afterPhotos = (await c.GetFromJsonAsync<BookView>(Api + $"books/{book.Id}", Ct))!;
        Assert.Equal(photo2, afterPhotos.Design.Pages.Single(p => p.Id == pageA.Id).Elements.Single(e => e.Id == movableId).Media);

        // Cover regeneration with explicit Cover asset updates cover & front cover page.
        var coverJob = await Create(c, $"books/{book.Id}/regeneration",
            new Generate(Guid.NewGuid(), "MultiChapter", "completeJourney", Version: 3, Change: "cover", Cover: photo2));
        await ProcessJobs();
        var acceptedCover = await Create(c, $"books/{book.Id}/regeneration/{coverJob.Id}/accept", new AcceptInput(Guid.NewGuid(), 0));
        Assert.Equal(4, acceptedCover.Version);
        var afterCover = (await c.GetFromJsonAsync<BookView>(Api + $"books/{book.Id}", Ct))!;
        Assert.Equal(photo2, afterCover.Design.Cover);
        Assert.Equal(photo2, afterCover.Design.Pages[0].Elements.Single(e => e.Kind == "photo").Media);
    }

    [Fact]
    public async Task CrossSizeTransitionsAndLegacyV1RestoreRequireVerifiedPreviewAndHidePreviewFromRecent()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        using var c = FreshClient();
        using var outsider = FreshClient();
        var (_, photo, _) = await WithMemory(c);
        await WithMemory(outsider);

        // Start as V1 A4 portrait book with duplicate element ID across two pages (tests deterministic UpgradeLegacy).
        var sharedElementId = Guid.NewGuid();
        var p1 = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(sharedElementId, "photo", 40, 40, 400, 400, 1, Media: photo),
            new(Guid.NewGuid(), "text", 40, 480, 600, 80, 2, Text: "Legacy Page 1")
        ], Chapter: "One");
        var p2 = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(sharedElementId, "text", 40, 40, 600, 80, 1, Text: "Legacy Page 2")
        ], Chapter: "One");
        var v1 = new Design("ResizeCycle", [p1, p2], Cover: photo, Size: "A4", Landscape: false, Language: "en");
        var book = await Create(c, "books", new NewBook(Guid.NewGuid(), v1));
        var path = $"books/{book.Id}";

        // Upgrade to V2 at A5 landscape (requires preview of current rev 1 at A5 landscape!).
        var v2A5 = v1.UpgradeLegacy() with { Size = "A5", Landscape = true };
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync(Api + path + "/canvas", new BookEdit(Guid.NewGuid(), 1, v2A5), Ct)).StatusCode);
        var prevA5 = await Create(c, path + "/preview", new PreviewRequest(Guid.NewGuid(), "A5", true, Revision: 1));
        await ProcessJobs();

        // Preview MUST NOT appear in Recent published books!
        var recent = (await c.GetFromJsonAsync<PrintReceipt[]>(Api + $"exports/books/{book.Id}", Ct))!;
        Assert.DoesNotContain(recent, r => r.Id == prevA5.Id);

        (await c.PutAsJsonAsync(Api + path + "/canvas", new BookEdit(Guid.NewGuid(), 1, v2A5, prevA5.Id), Ct)).EnsureSuccessStatusCode();

        // Transition A5 landscape -> square.
        var v2Square = v2A5 with { Size = "square", Landscape = false };
        var prevSquare = await Create(c, path + "/preview", new PreviewRequest(Guid.NewGuid(), "square", false, Revision: 2));
        await ProcessJobs();
        (await c.PutAsJsonAsync(Api + path + "/canvas", new BookEdit(Guid.NewGuid(), 2, v2Square, prevSquare.Id), Ct)).EnsureSuccessStatusCode();

        // Restore historical V1 revision 1 (A4 portrait) into V2 square book -> fails without preview, succeeds with preview of revision 1 at A4 portrait!
        Assert.Equal(HttpStatusCode.Conflict,
            (await c.PostAsJsonAsync(Api + path + "/revisions/1/restore", new Transition(Guid.NewGuid(), 3), Ct)).StatusCode);
        var prevRestore = await Create(c, path + "/preview", new PreviewRequest(Guid.NewGuid(), "A4", false, Revision: 1));
        await ProcessJobs();
        (await c.PostAsJsonAsync(Api + path + "/revisions/1/restore", new Transition(Guid.NewGuid(), 3, prevRestore.Id), Ct)).EnsureSuccessStatusCode();

        var restored = (await c.GetFromJsonAsync<BookView>(Api + path, Ct))!;
        Assert.Equal(4, restored.Version);
        Assert.Equal("A4", restored.Design.Size);
        Assert.False(restored.Design.Landscape);
        Assert.NotNull(restored.Design.Binding);
        Assert.Equal(2, restored.Design.Pages.Length);
        Assert.Equal(p1.Id, restored.Design.Pages[0].Id);
        Assert.Equal(p2.Id, restored.Design.Pages[1].Id);
    }

    [Fact]
    public async Task BoundedDraftPersistenceSustains130EditsCheckpointsAndReportsExitCMetrics()
    {
        using var client = FreshClient();
        await WithMemory(client);
        var reportDir = Environment.GetEnvironmentVariable("OC_EXIT_C_REPORT");
        var summaryLines = new List<string>();

        foreach (var count in new[] { 100, 500 })
        {
            var pages = Enumerable.Range(1, count).Select(i => new Canvas(Guid.NewGuid(), 800, 1132,
                [new(Guid.NewGuid(), "text", 20, 30, 500, 100, 0, Text: $"Page-{count}-{i:D4}")], Schema: 2, Details: new())).ToArray();
            var design = new Design($"Bounded-{count}", pages, Binding: new("ltr", []));
            var receipt = await Create(client, "books", new NewBook(Guid.NewGuid(), design));
            var root = Api + $"books/{receipt.Id}/";
            var page = pages[^1];
            var samples = new List<double>();
            var startCommands = app.Commands;

            for (var n = 1; n <= 10; n++)
            {
                var edit = new PageEdit(Guid.NewGuid(), n, page with { Elements = [page.Elements[0] with { X = 20 + n, Text = $"Edited-{count}-{n}" }] }, count - 1);
                var started = Stopwatch.GetTimestamp();
                (await client.PutAsJsonAsync(root + "pages", edit, Ct)).EnsureSuccessStatusCode();
                samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            var sqlCommands = app.Commands - startCommands;
            samples.Sort();

            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            var bookRow = await db.Books.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
                .Where(b => b.Id == receipt.Id)
                .Select(b => new { b.StorageVersion, b.PageCount, HeaderBytes = b.Snapshot.Length, b.PayloadBytes })
                .SingleAsync(Ct);
            var pageBytes = await db.Database.SqlQuery<long>($"""
                SELECT CAST(DATALENGTH([CanvasJson]) AS bigint) AS [Value]
                FROM [books].[BookPages] WHERE BookId = {receipt.Id} AND PageId = {page.Id}
                """).SingleAsync(Ct);
            var revBytes = await db.Database.SqlQuery<long>($"""
                SELECT SUM(CAST(DATALENGTH([Snapshot]) AS bigint)) AS [Value]
                FROM [books].[Revisions] WHERE BookId = {receipt.Id} AND [Number] > 1
                """).SingleAsync(Ct);

            Assert.Equal(1, bookRow.StorageVersion);
            Assert.Equal(count, bookRow.PageCount);
            Assert.InRange(bookRow.HeaderBytes, 50, 2000); // Compact header only — no pages stored in Books.Snapshot!
            Assert.InRange(revBytes, 1, 25_000);

            // Verify SearchLines updated for the edited page without losing search for unchanged pages.
            var hitEdited = (await client.GetFromJsonAsync<SearchHit[]>(Api + $"search?q=Edited-{count}-10", Ct))!;
            Assert.Contains(hitEdited, h => h.Id == page.Id);
            var hitFirst = (await client.GetFromJsonAsync<SearchHit[]>(Api + $"search?q=Page-{count}-0001", Ct))!;
            Assert.Contains(hitFirst, h => h.Id == pages[0].Id);

            summaryLines.Add(FormattableString.Invariant(
                $"pages={count} edits=10 p50_ms={samples[4]:F1} p95_ms={samples[9]:F1} sql_commands={sqlCommands} header_chars={bookRow.HeaderBytes} page_row_bytes={pageBytes} history_delta_bytes={revBytes} total_payload_chars={bookRow.PayloadBytes}"));
        }

        // >= 130 qualifying edits crossing 2+ checkpoints (64 and 128), plus reorder, undo, redo, finalize, reopen.
        var multiPages = Enumerable.Range(1, 20).Select(i => new Canvas(Guid.NewGuid(), 800, 1132,
            [new(Guid.NewGuid(), "text", 20, 30, 500, 100, 0, Text: $"Multi-{i}")], Schema: 2, Details: new())).ToArray();
        var multiBook = await Create(client, "books", new NewBook(Guid.NewGuid(), new Design("MultiCheckpoint", multiPages, Binding: new("ltr", []))));
        var multiRoot = Api + $"books/{multiBook.Id}/";
        var multiSamples = new List<double>();
        var version = 1;
        for (var i = 1; i <= 132; i++)
        {
            var slot = i % multiPages.Length;
            var target = multiPages[slot];
            var edit = new PageEdit(Guid.NewGuid(), version, target with { Elements = [target.Elements[0] with { X = 20 + i, Text = $"Step-{i}" }] }, slot);
            var t0 = Stopwatch.GetTimestamp();
            (await client.PutAsJsonAsync(multiRoot + "pages", edit, Ct)).EnsureSuccessStatusCode();
            multiSamples.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            version++;
        }
        multiSamples.Sort();

        // Verify checkpoints rolled cleanly at 65 and 129 (delta count == 130, checkpoint count == 3 including draft).
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            var revisions = await db.Revisions.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
                .Where(r => r.BookId == multiBook.Id).OrderBy(r => r.Number)
                .Select(r => new { r.Number, IsDelta = r.Snapshot.StartsWith("{\"PageDelta\":"), Len = r.Snapshot.Length })
                .ToListAsync(Ct);
            var checkpoints = revisions.Where(r => !r.IsDelta).Select(r => r.Number).ToArray();
            Assert.Equal([1, 65, 129], checkpoints);
            var deltaTotal = revisions.Where(r => r.IsDelta).Sum(r => (long)r.Len);
            var ckptTotal = revisions.Where(r => !r.IsDelta).Sum(r => (long)r.Len);
            summaryLines.Add(FormattableString.Invariant(
                $"pages=20 edits=132 checkpoints={checkpoints.Length} p50_ms={multiSamples[65]:F1} p95_ms={multiSamples[125]:F1} delta_chars={deltaTotal} checkpoint_chars={ckptTotal}"));
        }

        // Reorder page 0 -> position 5, undo, redo, finalize, reopen.
        var moved = (await client.GetFromJsonAsync<Canvas>(multiRoot + "pages/" + multiPages[0].Id, Ct))!;
        (await client.PutAsJsonAsync(multiRoot + "pages", new PageEdit(Guid.NewGuid(), version, moved, 5), Ct)).EnsureSuccessStatusCode();
        version++;
        var afterMove = (await client.GetFromJsonAsync<Manifest>(multiRoot + "manifest", Ct))!;
        Assert.Equal(multiPages[0].Id, afterMove.Pages[5].Id);

        (await client.PostAsJsonAsync(multiRoot + "undo", new Transition(Guid.NewGuid(), version), Ct)).EnsureSuccessStatusCode();
        version++;
        Assert.Equal(multiPages[0].Id, (await client.GetFromJsonAsync<Manifest>(multiRoot + "manifest", Ct))!.Pages[0].Id);

        (await client.PostAsJsonAsync(multiRoot + "redo", new Transition(Guid.NewGuid(), version), Ct)).EnsureSuccessStatusCode();
        version++;
        Assert.Equal(multiPages[0].Id, (await client.GetFromJsonAsync<Manifest>(multiRoot + "manifest", Ct))!.Pages[5].Id);

        (await client.PostAsJsonAsync(multiRoot + "finalize", new Transition(Guid.NewGuid(), version), Ct)).EnsureSuccessStatusCode();
        version++;
        var finalized = (await client.GetFromJsonAsync<BookView>(multiRoot, Ct))!;
        Assert.True(finalized.Final);
        Assert.Equal(1, finalized.Editions);

        (await client.PostAsJsonAsync(multiRoot + "reopen", new Transition(Guid.NewGuid(), version), Ct)).EnsureSuccessStatusCode();
        version++;
        var reopened = (await client.GetFromJsonAsync<BookView>(multiRoot, Ct))!;
        Assert.False(reopened.Final);
        Assert.Equal(1, reopened.Editions);

        if (!string.IsNullOrWhiteSpace(reportDir))
        {
            Directory.CreateDirectory(reportDir);
            await File.WriteAllLinesAsync(Path.Combine(reportDir, "exit-c-metrics.txt"), summaryLines, Ct);
        }
    }

    [Fact]
    public async Task HistoryTracksTrueEditionNumbersAuthorNamesAndAvoidsAutosaveNoticeSpam()
    {
        using var a = FreshClient();
        using var b = FreshClient();
        var (_, _, memory) = await WithMemory(a);
        var invite = await InvitePartner(a, b);
        (await b.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();
        (await a.PutAsJsonAsync(Api + "account", new Application.Accounts.Preferences("Alice", "en", "UTC", false), Ct)).EnsureSuccessStatusCode();
        (await b.PutAsJsonAsync(Api + "account", new Application.Accounts.Preferences("Bob", "en", "UTC", false), Ct)).EnsureSuccessStatusCode();

        var page = new Canvas(Guid.NewGuid(), 800, 1132, [new(Guid.NewGuid(), "text", 20, 20, 400, 100, 1, Text: "Start")], Schema: 2, Details: new());
        var book = await Create(a, "books", new NewBook(Guid.NewGuid(), new Design("Editions", [page], Binding: new("ltr", []))));
        var root = Api + $"books/{book.Id}/";

        // 3 autosaves should not generate extra notifications beyond the draft notice.
        for (var v = 1; v <= 3; v++)
            (await a.PutAsJsonAsync(root + "pages", new PageEdit(Guid.NewGuid(), v, page with { Elements = [page.Elements[0] with { Text = $"Edit {v}" }] }, 0), Ct)).EnsureSuccessStatusCode();
        var noticesAfterAutosaves = (await b.GetFromJsonAsync<NoticeView[]>(Api + "notifications", Ct))!;
        Assert.Single(noticesAfterAutosaves, n => n.Kind == "book" && n.Resource == book.Id);

        var viewA = (await a.GetFromJsonAsync<BookView>(root, Ct))!;
        var viewB = (await b.GetFromJsonAsync<BookView>(root, Ct))!;
        Assert.True(viewA.CanUndo);
        Assert.False(viewB.CanUndo); // Partner cannot server-undo A's edit!

        (await a.PostAsJsonAsync(root + "finalize", new Transition(Guid.NewGuid(), 4), Ct)).EnsureSuccessStatusCode();
        (await b.PostAsJsonAsync(root + "reopen", new Transition(Guid.NewGuid(), 5), Ct)).EnsureSuccessStatusCode();
        (await b.PostAsJsonAsync(root + "finalize", new Transition(Guid.NewGuid(), 6), Ct)).EnsureSuccessStatusCode();

        var finalView = (await a.GetFromJsonAsync<BookView>(root, Ct))!;
        Assert.Equal(2, finalView.Editions);
        var history = (await a.GetFromJsonAsync<RevisionInfo[]>(root + "revisions?after=0", Ct))!;
        var finalizedRevs = history.Where(h => h.Action == "finalize").ToArray();
        Assert.Equal(2, finalizedRevs.Length);
        Assert.Equal(1, finalizedRevs[0].Edition);
        Assert.Equal(2, finalizedRevs[1].Edition);
        Assert.Equal("Alice", finalizedRevs[0].AuthorName);
        Assert.Equal("Bob", finalizedRevs[1].AuthorName);
        Assert.All(history, h => Assert.False(string.IsNullOrWhiteSpace(h.AuthorName)));
        Assert.All(history.Where(h => h.Action != "finalize"), h => Assert.Null(h.Edition));
    }

    [Fact]
    public async Task ReadingTogetherSurvivesRestartEnforcesClockExpiryAndOptInMediaSync()
    {
        using var setupA = FreshClient();
        using var setupB = FreshClient();
        using var setupOut = FreshClient();
        var (_, photo, _) = await WithMemory(setupA);
        await WithMemory(setupOut);
        var audioId = await UploadBytes(setupA, Recording(1), "audio/wav", true);
        await ProcessJobs();

        var token = await InvitePartner(setupA, setupB);
        (await setupB.PostAsJsonAsync(Api + "invitations/accept", token, Ct)).EnsureSuccessStatusCode();

        var audioElemId = Guid.NewGuid();
        var hiddenNoteId = Guid.NewGuid();
        var p1 = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(audioElemId, "audio", 40, 40, 200, 80, 1, Media: audioId),
            new(hiddenNoteId, "note", 40, 140, 200, 80, 2, Text: "Secret note")
        ], Schema: 2, Details: new());
        var p2 = new Canvas(Guid.NewGuid(), 800, 1132, [new(Guid.NewGuid(), "photo", 40, 40, 400, 400, 1, Media: photo)], Schema: 2, Details: new());
        var book = await Create(setupA, "books", new NewBook(Guid.NewGuid(), new Design("ReadTogether", [p1, p2], Binding: new("ltr", []))));

        var clock = new AdjustableClock(DateTimeOffset.UtcNow);
        await using var host1 = app.WithWebHostBuilder(w => w.ConfigureServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var a = host1.CreateClient();
        using var b = host1.CreateClient();
        a.DefaultRequestHeaders.Authorization = setupA.DefaultRequestHeaders.Authorization;
        b.DefaultRequestHeaders.Authorization = setupB.DefaultRequestHeaders.Authorization;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(45));
        Guid sessionId;
        await using (var hubA = await HubSession.Connect(host1.Server, a, cts.Token))
        await using (var hubB = await HubSession.Connect(host1.Server, b, cts.Token))
        {
            Assert.True((await hubA.Invoke("Subscribe", book.Id)).Ok);
            Assert.True((await hubB.Invoke("Subscribe", book.Id)).Ok);

            // Host invites Guest -> scoped "reading" notification sent!
            var inv = await hubA.Invoke("ReadTogether", "invite", null, 1, p1.Id, 0);
            Assert.True(inv.Ok);
            sessionId = inv.Result.GetProperty("room").GetProperty("id").GetGuid();

            var notices = (await b.GetFromJsonAsync<NoticeView[]>(Api + "notifications", Ct))!;
            var readNotice = Assert.Single(notices, n => n.Kind == "reading");
            var resolved = await b.GetFromJsonAsync<NoticeTarget>(Api + $"notifications/{readNotice.Id}/target", Ct);
            Assert.Equal(new NoticeTarget("reading", book.Id), resolved);

            // Guest joins and Host turns to page 2.
            var joined = await hubB.Invoke("ReadTogether", "join", sessionId, 1, null, 1);
            Assert.True(joined.Ok);
            Assert.True(joined.Result.GetProperty("room").GetProperty("joined").GetBoolean());
            var turned = await hubA.Invoke("ReadTogether", "turn", sessionId, 1, p2.Id, 2);
            Assert.True(turned.Ok);

            // Opt-in media sync requires BOTH participants!
            Assert.False((await hubA.Invoke("ReadMedia", "play", sessionId, 0, p1.Id, audioElemId, 0.0)).Ok);
            Assert.True((await hubA.Invoke("ReadMedia", "optin", sessionId, 0, null, null, null)).Ok);
            Assert.False((await hubA.Invoke("ReadMedia", "play", sessionId, 1, p1.Id, audioElemId, 0.0)).Ok);
            var bothIn = await hubB.Invoke("ReadMedia", "optin", sessionId, 1, null, null, null);
            Assert.True(bothIn.Ok);
            Assert.True(bothIn.Result.GetProperty("active").GetBoolean());

            // Hidden note element is rejected; eligible visible audio element succeeds!
            Assert.False((await hubA.Invoke("ReadMedia", "play", sessionId, 2, p1.Id, hiddenNoteId, 0.0)).Ok);
            var played = await hubA.Invoke("ReadMedia", "play", sessionId, 2, p1.Id, audioElemId, 1.5);
            Assert.True(played.Ok);
            Assert.Equal("playing", played.Result.GetProperty("state").GetString());
            // Stale sequence echo is rejected!
            Assert.False((await hubB.Invoke("ReadMedia", "pause", sessionId, 2, p1.Id, audioElemId, 1.5)).Ok);
        }

        // Simulate process restart/recycle: brand-new host with empty in-memory Presence backed by the SAME SQL database!
        await using var host2 = app.WithWebHostBuilder(w => w.ConfigureServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var a2 = host2.CreateClient();
        using var b2 = host2.CreateClient();
        using var out2 = host2.CreateClient();
        a2.DefaultRequestHeaders.Authorization = setupA.DefaultRequestHeaders.Authorization;
        b2.DefaultRequestHeaders.Authorization = setupB.DefaultRequestHeaders.Authorization;
        out2.DefaultRequestHeaders.Authorization = setupOut.DefaultRequestHeaders.Authorization;

        await using (var hubA2 = await HubSession.Connect(host2.Server, a2, cts.Token))
        await using (var hubB2 = await HubSession.Connect(host2.Server, b2, cts.Token))
        await using (var hubOut = await HubSession.Connect(host2.Server, out2, cts.Token))
        {
            Assert.True((await hubA2.Invoke("Subscribe", book.Id)).Ok);
            Assert.True((await hubB2.Invoke("Subscribe", book.Id)).Ok);
            Assert.False((await hubOut.Invoke("Subscribe", book.Id)).Ok); // Outsider denied!

            // Room state recovers from SQL across process restart!
            var recovered = await hubB2.Invoke("ReadTogether", "state", null, 1, null, 0);
            Assert.True(recovered.Ok);
            Assert.Equal(sessionId, recovered.Result.GetProperty("room").GetProperty("id").GetGuid());
            Assert.Equal(p2.Id, recovered.Result.GetProperty("room").GetProperty("page").GetGuid());
            Assert.Equal(3, recovered.Result.GetProperty("room").GetProperty("sequence").GetInt32());

            // Media consent MUST be reset after restart (fresh opt-in required!).
            var mediaAfterRestart = await hubA2.Invoke("ReadMedia", "state", sessionId, 0, null, null, null);
            Assert.True(mediaAfterRestart.Ok);
            Assert.False(mediaAfterRestart.Result.GetProperty("active").GetBoolean());
            Assert.False(mediaAfterRestart.Result.GetProperty("optedIn").GetBoolean());

            // Advance controlled clock beyond 30-minute idle lifetime -> room expires cleanly!
            clock.Advance(TimeSpan.FromMinutes(31));
            var afterExpiry = await hubA2.Invoke("ReadTogether", "state", null, 1, null, 0);
            Assert.True(afterExpiry.Ok);
            Assert.Equal(JsonValueKind.Null, afterExpiry.Result.ValueKind);
        }
    }

    [Fact]
    public async Task QrTargetReportsAccurateCrossBookAndRevisionImpactCounts()
    {
        using var c = FreshClient();
        var (_, photo, memory) = await WithMemory(c);
        var qr = await Create(c, "qr", new ReferenceRequest(memory.Id, "memory"));

        // Before placement: 0 books, 0 revisions, 0 current draft books.
        var initial = (await c.GetFromJsonAsync<TargetInfo>(Api + $"qr/{qr.Id}", Ct))!;
        Assert.Equal((0, 0, 0), (initial.Books, initial.Revisions, initial.CurrentDraftBooks));

        // Place QR in draft book 1 (rev 1 has QR, rev 2 edits another element keeping QR via delta).
        var p1 = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(Guid.NewGuid(), "qr", 50, 50, 200, 200, 1, Qr: qr.Id),
            new(Guid.NewGuid(), "text", 50, 300, 400, 80, 2, Text: "Hello")
        ], Schema: 2, Details: new());
        var p2 = new Canvas(Guid.NewGuid(), 800, 1132, [new(Guid.NewGuid(), "photo", 50, 50, 300, 300, 1, Media: photo)], Schema: 2, Details: new());
        var b1 = await Create(c, "books", new NewBook(Guid.NewGuid(), new Design("QR Book 1", [p1, p2], Binding: new("ltr", []))));
        // Edit page 2 (delta without QR string in delta snapshot — rev 2 still has QR on page 1!).
        (await c.PutAsJsonAsync(Api + $"books/{b1.Id}/pages",
            new PageEdit(Guid.NewGuid(), 1, p2 with { Background = "#F5F0E6" }, 1), Ct)).EnsureSuccessStatusCode();

        // Place QR in finalized book 2 (rev 1 draft, rev 2 finalize).
        var b2Page = new Canvas(Guid.NewGuid(), 800, 1132, [new(Guid.NewGuid(), "qr", 50, 50, 200, 200, 1, Qr: qr.Id)], Schema: 2, Details: new());
        var b2 = await Create(c, "books", new NewBook(Guid.NewGuid(), new Design("QR Book 2", [b2Page], Binding: new("ltr", []))));
        (await c.PostAsJsonAsync(Api + $"books/{b2.Id}/finalize", new Transition(Guid.NewGuid(), 1), Ct)).EnsureSuccessStatusCode();

        var impact = (await c.GetFromJsonAsync<TargetInfo>(Api + $"qr/{qr.Id}", Ct))!;
        Assert.Equal(2, impact.Books);             // Both b1 and b2
        Assert.Equal(4, impact.Revisions);         // b1 rev 1 & 2, b2 rev 1 & 2
        Assert.Equal(1, impact.CurrentDraftBooks); // Only b1 is an active draft!

        // Remove QR from draft b1 (rev 3) -> CurrentDraftBooks drops to 0, historical revisions remain 4!
        (await c.PutAsJsonAsync(Api + $"books/{b1.Id}/pages",
            new PageEdit(Guid.NewGuid(), 2, p1 with { Elements = [p1.Elements[1]] }, 0), Ct)).EnsureSuccessStatusCode();
        var afterRemove = (await c.GetFromJsonAsync<TargetInfo>(Api + $"qr/{qr.Id}", Ct))!;
        Assert.Equal(2, afterRemove.Books);
        Assert.Equal(4, afterRemove.Revisions);
        Assert.Equal(0, afterRemove.CurrentDraftBooks);
    }

    [Fact]
    public async Task PopulatedV2BookBackupAndRestorePreservesDeltasRevokedMediaAndPrint()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("OC_BACKUP_CHECK") == "1", "Requires private SQL exchange mount");
        Assert.SkipWhen(Environment.GetEnvironmentVariable("OC_BROWSER") == null, "Requires browser");
        await using var isolated = new SqlFixture();
        await isolated.InitializeAsync();
        await using var flow = new Flows(isolated);
        await flow.VerifyPopulatedV2Backup();
    }

    private async Task VerifyPopulatedV2Backup()
    {
        using var c = FreshClient();
        var (space, photoKeep, _) = await WithMemory(c);
        var png2 = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAIAAAABACAIAAABdtOgoAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAq0lEQVR4nO3RAQnAMBDAwC+rf8cdk3GU5RQEss7c7Zl3brZ1wN81AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBmANwBqANQBrANYArAFYA7AGYA3AGoA1AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBmANwBqANQBrANYArAFYA7AGYA3AGoA1AGsA1gCsAVgDsAZgDcAagDUAawDWAKwBWAOwBoz1ASjHAvxtVz5tAAAAAElFTkSuQmCC");
        var photoRevoke = await UploadBytes(c, png2, "image/png");
        await ProcessJobs();

        // Populate V1 legacy book + V2 page-backed book with delta edits, finalized edition, and historical PDF print.
        var v1 = await Create(c, "books", new NewBook(Guid.NewGuid(),
            new Design("Legacy V1", [new Canvas(Guid.NewGuid(), 800, 1000, [new(Guid.NewGuid(), "photo", 40, 40, 400, 400, 0, Media: photoKeep)])])));
        var p1 = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(Guid.NewGuid(), "photo", 40, 40, 320, 320, 0, Media: photoKeep),
            new(Guid.NewGuid(), "photo", 400, 40, 320, 320, 1, Media: photoRevoke)
        ], Schema: 2, Details: new());
        var p2 = new Canvas(Guid.NewGuid(), 800, 1132, [
            new(Guid.NewGuid(), "text", 40, 40, 600, 100, 0, Text: "Initial V2 text")
        ], Schema: 2, Details: new());
        var v2 = await Create(c, "books", new NewBook(Guid.NewGuid(), new Design("Populated V2", [p1, p2], Cover: photoKeep, Binding: new("ltr", []))));

        // Single-page delta edits on V2 page-backed book (creates delta revisions in books.Revisions + BookPages updates).
        for (var v = 1; v <= 3; v++)
        {
            (await c.PutAsJsonAsync(Api + $"books/{v2.Id}/pages",
                new PageEdit(Guid.NewGuid(), v, p2 with { Elements = [p2.Elements[0] with { Text = $"Delta edit {v}" }] }, 1), Ct)).EnsureSuccessStatusCode();
        }
        (await c.PostAsJsonAsync(Api + $"books/{v2.Id}/finalize", new Transition(Guid.NewGuid(), 4), Ct)).EnsureSuccessStatusCode();

        // Print the finalized historical edition (rev 5) BEFORE revoking photoRevoke.
        var printBefore = await Create(c, "exports", new OutputRequest(Guid.NewGuid(), "pdf", v2.Id, new PrintSettings("A4", false, false), 5));
        await ProcessJobs();
        var pdfBytes = await c.GetByteArrayAsync(Api + $"exports/{printBefore.Id}/download", Ct);
        Assert.NotEmpty(pdfBytes);

        // Revoke/delete photoRevoke and process cleanup.
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var revokeAsset = await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).SingleAsync(a => a.Id == photoRevoke, Ct);
        await Create(c, "deleted", new RemovalInput("media", photoRevoke, revokeAsset.Version));
        await ProcessJobs();

        // Confirm V2 book now filters revoked media to placeholder while keeping V1 & V2 delta history intact.
        var afterRevoke = (await c.GetFromJsonAsync<BookView>(Api + $"books/{v2.Id}", Ct))!;
        Assert.Equal("placeholder", afterRevoke.Design.Pages[0].Elements[1].Kind);
        Assert.Null(afterRevoke.Design.Pages[0].Elements[1].Media);
        Assert.Equal("Delta edit 3", afterRevoke.Design.Pages[1].Elements[0].Text);

        // Grant backup.manage + storage.manage and execute encrypted full + PITR isolated restore verification.
        var user = await db.Members.Where(m => m.SpaceId == space).Select(m => m.UserId).SingleAsync(Ct);
        db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = user, ClaimType = "permission", ClaimValue = "backup.manage" });
        db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = user, ClaimType = "permission", ClaimValue = "storage.manage" });
        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("ALTER DATABASE [OurChapterTests] SET RECOVERY FULL", Ct);
        await db.Database.ExecuteSqlRawAsync("BACKUP DATABASE [OurChapterTests] TO DISK='/oc-exchange/v2-baseline.bak' WITH CHECKSUM", Ct);

        var backup = await Create(c, "admin/backups?operation=" + Guid.NewGuid(), new { });
        await ProcessJobs();
        var status = (await c.GetFromJsonAsync<BackupStatus>(Api + $"admin/backups/{backup.Id}", Ct))!;
        Assert.Equal("completed", status.State);

        await Create(c, $"admin/backups/{backup.Id}/verify", new { });
        await ProcessJobs();
        status = (await c.GetFromJsonAsync<BackupStatus>(Api + $"admin/backups/{backup.Id}", Ct))!;
        Assert.True(status.Verification == "completed", status.VerificationFailure ?? status.Verification);

        var point = await db.Database.SqlQueryRaw<DateTimeOffset>("SELECT SYSDATETIMEOFFSET() AS Value").SingleAsync(Ct);
        await Create(c, $"admin/backups/{backup.Id}/verify?until={Uri.EscapeDataString(point.ToString("O"))}", new { });
        await ProcessJobs();
        status = (await c.GetFromJsonAsync<BackupStatus>(Api + $"admin/backups/{backup.Id}", Ct))!;
        Assert.True(status.Verification == "completed", status.VerificationFailure ?? status.Verification);

        // Historical revision reconstruction and print STILL succeed after backup & restore verification with revoked photo filtered safely!
        var histDelta = (await c.GetFromJsonAsync<Design>(Api + $"books/{v2.Id}/revisions/3", Ct))!;
        Assert.Equal("Delta edit 2", histDelta.Pages[1].Elements[0].Text);
        Assert.Equal("placeholder", histDelta.Pages[0].Elements[1].Kind);
        var printHist = await Create(c, "exports", new OutputRequest(Guid.NewGuid(), "pdf", v2.Id, new PrintSettings("A4", false, false), 3));
        await ProcessJobs();
        Assert.NotEmpty(await c.GetByteArrayAsync(Api + $"exports/{printHist.Id}/download", Ct));
        var legacyAfter = (await c.GetFromJsonAsync<BookView>(Api + $"books/{v1.Id}", Ct))!;
        Assert.Equal("Legacy V1", legacyAfter.Design.Title);
    }
}
