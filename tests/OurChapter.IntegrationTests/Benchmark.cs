using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using OurChapter.Infrastructure.Persistence;
using UglyToad.PdfPig;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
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
            results.Add(FormattableString.Invariant($"{name} {samples.Count} {samples[(int)Math.Ceiling(samples.Count * .95) - 1]:F1} {samples[^1]:F1}"));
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
