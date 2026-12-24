using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using OurChapter.Application.Governance;
using OurChapter.Infrastructure;
using System.IO.Compression;
using Microsoft.Data.SqlClient;
using System.Xml.Linq;
using OurChapter.Domain;
using OurChapter.Infrastructure.Persistence;
using UglyToad.PdfPig;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    private async Task SearchPlans(OurChapterDbContext db, HttpClient client, string query, string root)
    {
        var commands = new List<SqlCommand>();
        app.ObserveSearch = sql => commands.Add(sql.Clone());
        try { await client.GetFromJsonAsync<SearchHit[]>(query, Ct); }
        finally { app.ObserveSearch = null; }
        Assert.NotEmpty(commands);
        await using var connection = new SqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(Ct);
        var lines = new List<string>();
        connection.InfoMessage += (_, e) => lines.AddRange(e.Errors.Cast<SqlError>()
            .Where(x => x.Message.Contains("logical reads", StringComparison.Ordinal)).Select(x => x.Message));
        using var setup = new SqlCommand("SET STATISTICS IO ON; SET STATISTICS XML ON", connection);
        await setup.ExecuteNonQueryAsync(Ct);
        foreach (var command in commands)
        {
            using var sql = command;
            sql.Connection = connection;
            sql.Transaction = null;
            var start = Stopwatch.GetTimestamp();
            await using var reader = await sql.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct)) { }
            Assert.True(await reader.NextResultAsync(Ct) && await reader.ReadAsync(Ct));
            var plan = XDocument.Parse(reader.GetString(0));
            var operators = plan.Descendants().Where(e => e.Name.LocalName == "RelOp")
                .Select(e => e.Attribute("PhysicalOp")?.Value).Distinct();
            lines.Add($"plan {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1}ms {string.Join(", ", operators)}");
        }
        await File.WriteAllLinesAsync(Path.Combine(root, "search-io.log"), lines, Ct);
    }

    [Fact]
    public async Task HistoryWorkload()
    {
        using var client = FreshClient();
        using var other = FreshClient();
        var (space, photo, original) = await WithMemory(client);
        await WithMemory(other);
        var user = (await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!.Id;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        scope.ServiceProvider.GetRequiredService<Actor>().Bind(user, Guid.Empty, space, "", "en", "UTC");
        var category = await db.Categories.Where(c => c.SpaceId == space).Select(c => c.Id).FirstAsync(Ct);
        var source = Tag.Create(space, "Trip", user, now);
        var target = Tag.Create(space, "Weekend", user, now);
        db.Tags.AddRange(source, target);
        for (int i = 0; i < 1100; i++)
        {
            var entry = Memory.Create(space, new($"Journey أَمَل {i}", new(2024, 1, 1), [photo], [category],
                Tags: i % 2 == 0 ? ["Trip", "Weekend"] : ["Trip"]));
            entry.Record(user, now, true);
            db.Memories.Add(entry);
            db.MemoryTags.Add(new(space, entry.Id, source.Id));
            if (i % 2 == 0) db.MemoryTags.Add(new(space, entry.Id, target.Id));
        }
        for (int b = 0; b < 12; b++)
        {
            var design = new Design($"Journey {b}", Enumerable.Range(0, 10).Select(i => new Canvas(Guid.NewGuid(), 500, 500,
                [new(Guid.NewGuid(), "photo", 0, 0, 100, 100, 0, Media: photo),
                 new(Guid.NewGuid(), "text", 0, 100, 400, 80, 1, Text: $"Journey أمل {i}")], Chapter: "أَمَل")).ToArray());
            var book = Book.Draft(space, design);
            db.Books.Add(book);
            db.Revisions.Add(book.Record(user, Guid.NewGuid(), "draft"));
            for (int i = 1; i < 10; i++) db.Revisions.Add(book.Save(i, user, Guid.NewGuid(), design));
        }
        var session = Guid.NewGuid();
        for (int i = 0; i < 2000; i++)
            db.Publications.Add(Publication.Queue(user, session, space, Guid.NewGuid(), "world", null, null, "{}", now));
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var results = new List<string>();
        async Task Measure(string name, Func<Task> run)
        {
            var before = app.Commands;
            var bytes = GC.GetTotalAllocatedBytes();
            var start = Stopwatch.GetTimestamp();
            await run();
            results.Add(FormattableString.Invariant($"{name} {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} {app.Commands - before} {GC.GetTotalAllocatedBytes() - bytes} {Process.GetCurrentProcess().PeakWorkingSet64}"));
        }
        var query = Api + "search?q=" + Uri.EscapeDataString("Journey امل") + "&offset=1050";
        Assert.Empty((await other.GetFromJsonAsync<SearchHit[]>(query.Replace("1050", "0"), Ct))!);
        if (Environment.GetEnvironmentVariable("OC_REPORT_DIR") is string plans)
            await SearchPlans(db, client, query, plans);
        await client.GetFromJsonAsync<SearchHit[]>(query, Ct);
        var latencies = new List<double>();
        await Measure("mixed-search", async () =>
        {
            for (int i = 0; i < 10; i++)
            {
                var begin = Stopwatch.GetTimestamp();
                Assert.Equal(30, (await client.GetFromJsonAsync<SearchHit[]>(query, Ct))!.Length);
                latencies.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
            }
        });
        latencies.Sort();
        results.Add(FormattableString.Invariant($"mixed-percentiles 10 {latencies[4]:F1} {latencies[9]:F1} {latencies[9]:F1}"));
        await Measure("rename", async () => (await client.PutAsJsonAsync(Api + "tags/" + source.Id,
            new { Name = "Holiday", source.Version }, Ct)).EnsureSuccessStatusCode());
        await Measure("merge", () => Create(client, $"tags/{source.Id}/merge",
            new { Version = 2, Target = target.Id, TargetVersion = target.Version }));
        Assert.Equal(1100, await db.MemoryTags.CountAsync(t => t.SpaceId == space && t.TagId == target.Id, Ct));
        Assert.False(await db.MemoryTags.AnyAsync(t => t.TagId == source.Id, Ct));
        Assert.Equal(1100, await db.Memories.CountAsync(m => m.SpaceId == space && m.Version == 3, Ct));
        Assert.Equal(2200, await db.Audits.CountAsync(a => a.SpaceId == space && a.ResourceType == "memory" && a.ResourceVersion >= 2, Ct));
        var export = await Create(client, "exports", new OutputRequest(Guid.NewGuid(), "world"));
        await Prioritize(db, export.Id);
        using var worker = app.Services.CreateScope();
        await Measure("archive", async () => Assert.True(await worker.ServiceProvider.GetRequiredService<JobPump>().Once(Ct)));
        using (var zip = ZipFile.OpenRead(Path.Combine(app.Root, $"{export.Id:N}.zip")))
        {
            Assert.Equal(1101, zip.Entries.Count(e => e.FullName.StartsWith("memories/", StringComparison.Ordinal)));
            Assert.Equal(120, zip.Entries.Count(e => e.FullName.StartsWith("revisions/", StringComparison.Ordinal)));
            Assert.Single(zip.Entries, e => e.FullName.StartsWith("originals/", StringComparison.Ordinal));
        }
        await Measure("revoke", () => Create(client, "deleted", new RemovalInput("memory", original.Id, original.Version)));
        Assert.Equal(2000, await db.Publications.CountAsync(p => p.SpaceId == space && p.Session == session && p.State == "revoked" && p.Version == 2, Ct));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync(Api + $"exports/{export.Id}/download", Ct)).StatusCode);
        if (Environment.GetEnvironmentVariable("OC_REPORT_DIR") is string root)
            await File.WriteAllLinesAsync(Path.Combine(root, "history.log"), results, Ct);
    }

    [Fact]
    public async Task RepresentativeWorkload()
    {
        var root = Environment.GetEnvironmentVariable("OC_REPORT_DIR");
        Assert.SkipWhen(root == null || Environment.GetEnvironmentVariable("OC_SCANNER") == null || Environment.GetEnvironmentVariable("OC_BROWSER") == null,
            "Set OC_REPORT_DIR, OC_SCANNER and OC_BROWSER for load measurement");
        var email = Address();
        using var client = FreshClient();
        await SignedIn(email, client);
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OurChapterDbContext>();
        db.Catalog.Add(CatalogItem.Create("category", "Sample", "عينة", null));
        await db.SaveChangesAsync(Ct);
        var photo = await UploadPhoto(client);
        var space = await Create(client, "space", new Personalize("Test", photo));
        var profile = (await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        sp.GetRequiredService<Actor>().Bind(profile.Id, Guid.Empty, space.Id, email, "en", "UTC");
        var category = await db.Categories.Where(c => c.SpaceId == space.Id).Select(c => c.Id).FirstAsync(Ct);
        var pages = Enumerable.Range(1, 500).Select(i => new Canvas(Guid.NewGuid(), 800, 1000,
            [new(Guid.NewGuid(), "text", 10, 20, 700, 100, 0, Text: "Chapter ذكرى " + i)])).ToArray();
        var book = Book.Draft(space.Id, new("Performance", pages));
        db.Books.Add(book);
        db.Revisions.Add(book.Record(profile.Id, Guid.NewGuid(), "draft"));
        for (int i = 0; i < 1000; i++)
        {
            var memory = Memory.Create(space.Id, new MemoryContent($"ذكرى {i}", new DateOnly(2018, 1, 1).AddDays(i), [photo], [category],
                Description: "Example", Location: $"City {i % 10}", Tags: ["sample"]));
            memory.Record(profile.Id, sp.GetRequiredService<TimeProvider>().GetUtcNow(), true);
            db.Memories.Add(memory);
        }
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var stats = (await client.GetFromJsonAsync<Application.Journey.JourneyStats>(Api + "journey", Ct))!;
        Assert.Equal(1000, stats.Memories);
        Assert.Equal(1, stats.Photos);
        Assert.Equal(10, stats.Locations);
        Assert.Null(stats.Days);
        var review = (await client.GetFromJsonAsync<Application.Journey.YearReview>(Api + "journey/review/2019", Ct))!;
        Assert.Equal(365, review.Total);
        Assert.Equal(28, review.ByMonth[2]);
        Assert.Equal(50, review.Memories.Items.Count);
        Assert.Equal(new DateOnly(2019, 1, 1), review.Memories.Items[0].Date);
        var results = new List<string>();
        async Task<double> Measure(string path)
        {
            var start = Stopwatch.GetTimestamp();
            using var response = path == "auth/login"
                ? await client.PostAsJsonAsync(Api + path, new Login(email, password), Ct)
                : await client.GetAsync(Api + path, Ct);
            response.EnsureSuccessStatusCode();
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        void Report(string name, List<double> samples)
        {
            samples.Sort();
            double Percentile(double fraction) => samples[(int)Math.Ceiling(samples.Count * fraction) - 1];
            results.Add(FormattableString.Invariant($"{name} {samples.Count} {Percentile(.50):F1} {Percentile(.95):F1} {Percentile(.99):F1}"));
        }
        string[] paths = ["auth/login", "memories?limit=30&offset=300", "memories?category=" + category, "media", $"books/{book.Id}/pages/{pages[^1].Id}", "journey"];
        string[] labels = ["login", "gallery", "category", "media", "book-page", "stats"];
        for (int i = 0; i < paths.Length; i++)
        {
            await Measure(paths[i]);
            List<double> samples = [];
            for (int j = 0; j < 20; j++) samples.Add(await Measure(paths[i]));
            Report(labels[i], samples);
        }
        foreach (var path in new[] { "search?q=" + Uri.EscapeDataString("ذكرى"), "activities" })
        {
            await Measure(path);
            var samples = new List<double>();
            for (var i = 0; i < 20; i++) samples.Add(await Measure(path));
            Report(path.Split('?')[0], samples);
        }
        var concurrent = new List<double>();
        for (int i = 0; i < 10; i++) concurrent.AddRange(await Task.WhenAll(paths.Skip(1).Select(Measure)));
        Report("five-parallel", concurrent);
        var editId = await db.Memories.Where(m => m.SpaceId == space.Id).OrderByDescending(m => m.Date).Select(m => m.Id).FirstAsync(Ct);
        var editPath = Api + "memories/" + editId;
        var entryToEdit = (await client.GetFromJsonAsync<MemoryView>(editPath, Ct))!;
        async Task<double> Edit(int index)
        {
            var start = Stopwatch.GetTimestamp();
            using var res = await client.PutAsJsonAsync(editPath + "?version=" + (entryToEdit.Version + index),
                entryToEdit.Content with { Description = "Updated " + index }, Ct);
            res.EnsureSuccessStatusCode();
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        concurrent.Clear();
        for (int i = 0; i < 20; i++) concurrent.AddRange(await Task.WhenAll(Measure(paths[1]), Measure(paths[4]), Edit(i)));
        Report("two-reads-one-write", concurrent);
        Assert.Equal(entryToEdit.Version + 20, (await client.GetFromJsonAsync<MemoryView>(editPath, Ct))!.Version);
        var chosen = await db.Memories.Where(m => m.SpaceId == space.Id).OrderBy(m => m.Date).Take(100).Select(m => m.Id).ToArrayAsync(Ct);
        var compose = Stopwatch.StartNew();
        var generated = await Create(client, "books/generation/jobs", new Application.Books.Generate(Guid.NewGuid(), "100 memories",
            "selectedMemories", chosen, Styles: ["photoFirst"]));
        await ProcessJobs();
        var proposal = await client.GetFromJsonAsync<Application.Books.Proposals>(Api + $"books/generation/jobs/{generated.Id}/proposals", Ct);
        Assert.Equal(101, Assert.Single(proposal!.Choices).Design.Pages.Count(p => p.Elements.Any(e => e.Kind == "photo")));
        results.Add("compose-100-memories-ms " + compose.ElapsedMilliseconds);
        var job = await Create(client, "exports", new OutputRequest(Guid.NewGuid(), "pdf", book.Id));
        var timer = Stopwatch.StartNew();
        await ProcessJobs();
        results.Add("queue-drain-including-500-page-pdf-ms " + timer.ElapsedMilliseconds);
        var render = await db.Jobs.AsNoTracking().SingleAsync(j => j.Target == job.Id && j.Kind == "export", Ct);
        Assert.True(render.Done && !render.Failed && render.Created <= render.Started && render.Started <= render.Completed);
        results.Add(FormattableString.Invariant($"pdf-queue-ms {(render.Started - render.Created)!.Value.TotalMilliseconds:F1} execution-ms {(render.Completed - render.Started)!.Value.TotalMilliseconds:F1} attempts {render.Attempts}"));
        if (Environment.GetEnvironmentVariable("OC_MEDIA_FIXTURES") is string fixtures &&
            Directory.Exists(Path.Combine(fixtures, "print")))
        {
            var photos = Directory.GetFiles(Path.Combine(fixtures, "print"), "*.jpg").Order().ToArray();
            var uploads = photos.Select(f => new Upload("shared", "image/jpeg", new FileInfo(f).Length)).ToArray();
            var url = Api + "media/uploads";
            var batch = (await (await client.PostAsJsonAsync(url, uploads, Ct)).EnsureSuccessStatusCode()
                .Content.ReadFromJsonAsync<UploadState[]>(Ct))!;
            timer.Restart();
            for (int i = 0; i < photos.Length; i++)
            {
                var bytes = await File.ReadAllBytesAsync(photos[i], Ct);
                const int chunk = 4 * 1024 * 1024;
                for (int offset = 0; offset < bytes.Length; offset += chunk)
                {
                    using var content = new ByteArrayContent(bytes, offset, Math.Min(chunk, bytes.Length - offset));
                    (await client.PutAsync(url + "/" + batch[i].Id + "?offset=" + offset, content, Ct)).EnsureSuccessStatusCode();
                }
            }
            await ProcessJobs();
            results.Add($"photos {photos.Length} bytes {uploads.Sum(u => u.Size)} largest {uploads.Max(u => u.Size)} upload-scan-derivatives-ms {timer.ElapsedMilliseconds}");
            var memories = new List<Guid>();
            for (int i = 0; i < 24; i++)
            {
                var entry = Memory.Create(space.Id, new MemoryContent($"Album {i}", new DateOnly(2024, 1, i + 1),
                    [batch[i % batch.Length].Id], [category]));
                entry.Record(profile.Id, sp.GetRequiredService<TimeProvider>().GetUtcNow(), true);
                db.Memories.Add(entry);
                memories.Add(entry.Id);
            }
            await db.SaveChangesAsync(Ct);
            const string generation = "books/generation/jobs";
            timer.Restart();
            var request = await Create(client, generation, new Application.Books.Generate(Guid.NewGuid(), "Photos",
                "selectedMemories", memories.ToArray(), Styles: ["photoFirst"]));
            await ProcessJobs();
            var accepted = await Create(client, $"{generation}/{request.Id}/accept", new { Operation = Guid.NewGuid(), Index = 0 });
            results.Add("album-generation-accept-ms " + timer.ElapsedMilliseconds);
            timer.Restart();
            var album = await Create(client, "exports", new OutputRequest(Guid.NewGuid(), "pdf", accepted.Id,
                new PrintSettings(HighQuality: true, PageNumbers: true)));
            await ProcessJobs();
            var bytesPdf = await client.GetByteArrayAsync(Api + $"exports/{album.Id}/download", Ct);
            using var printed = PdfDocument.Open(bytesPdf);
            Assert.Equal(25, printed.GetPages().Count(page => page.NumberOfImages > 0));
            results.Add($"album-pages {printed.NumberOfPages} pdf-bytes {bytesPdf.Length} export-download-inspect-ms {timer.ElapsedMilliseconds}");
        }
        results.Add("process-peak-working-set-bytes " + Process.GetCurrentProcess().PeakWorkingSet64);
        results.Add("private-directory-bytes " + Directory.EnumerateFiles(app.Root).Sum(x => new FileInfo(x).Length));
        await File.WriteAllLinesAsync(Path.Combine(root!, "load.log"), results, Ct);
        var data = await client.GetByteArrayAsync(Api + "exports/" + job.Id + "/download", Ct);
        using var pdf = PdfDocument.Open(data);
        Assert.Equal(500, pdf.NumberOfPages);
        await db.Database.OpenConnectionAsync(Ct);
        await using var sql = db.Database.GetDbConnection().CreateCommand();
        sql.CommandText = "SET STATISTICS XML ON";
        await sql.ExecuteNonQueryAsync(Ct);
        try
        {
            sql.CommandText = "SELECT Id, Title, [Date], [Primary] FROM memories.Memories WHERE SpaceId = @id AND Deleted IS NULL ORDER BY [Date], Id OFFSET 300 ROWS FETCH NEXT 30 ROWS ONLY";
            sql.Parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@id", space.Id));
            await using var reader = await sql.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct)) { }
            Assert.True(await reader.NextResultAsync(Ct));
            Assert.True(await reader.ReadAsync(Ct));
            var plan = reader.GetString(0);
            Assert.Contains("ShowPlanXML", plan);
            await File.WriteAllTextAsync(Path.Combine(root!, "browse.xml"), plan, Ct);
        }
        finally
        {
            sql.CommandText = "SET STATISTICS XML OFF";
            sql.Parameters.Clear();
            await sql.ExecuteNonQueryAsync(Ct);
            await db.Database.CloseConnectionAsync();
        }
    }
}
