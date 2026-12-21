using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Media;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task AllApprovedContainersPreserveOriginals()
    {
        var root = Environment.GetEnvironmentVariable("OC_MEDIA_FIXTURES");
        Assert.SkipWhen(root == null || Environment.GetEnvironmentVariable("OC_SCANNER") == null, "Requires synthetic files and scanner");
        using var c = FreshClient();
        await SignedIn(Address(), c);
        string[] types = ["image/jpeg","image/png","image/webp","image/heic","video/mp4","video/quicktime","video/webm",
            "audio/mpeg","audio/wav","audio/mp4","audio/ogg","audio/aac","application/pdf","text/plain",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document"];
        var extensions = "jpg png webp heic mp4 mov webm mp3 wav m4a ogg aac pdf txt docx".Split(' ');
        var fixtures = extensions.Select(e => File.ReadAllBytes(Directory.GetFiles(root!, "*." + e).Single())).ToArray();
        var uploads = types.Select((t, i) => new Upload("personal", t, fixtures[i].Length, t == "audio/wav")).ToArray();
        var url = Api + "media/uploads";
        var batch = await (await c.PostAsJsonAsync(url, uploads, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct);
        var report = new List<string>();
        for (var i = 0; i < uploads.Length; i++)
        {
            var id = batch![i].Id;
            var address = url + "/" + id;
            using var payload = new ByteArrayContent(fixtures[i]);
            (await c.PutAsync(address + "?offset=0", payload, Ct)).EnsureSuccessStatusCode();
            var timer = Stopwatch.StartNew();
            await ProcessJobs();
            report.Add(types[i] + " " + timer.ElapsedMilliseconds);
            var result = await c.GetFromJsonAsync<UploadState>(address, Ct);
            Assert.True(result!.State == "ready", types[i] + " " + result.State);
            var file = Api + "media/" + id;
            Assert.Equal(fixtures[i], await c.GetByteArrayAsync(file + "?original=true", Ct));
            if (i < 12) Assert.NotEmpty(await c.GetByteArrayAsync(file + "?preview=true", Ct));
            if (i is >= 4 and < 12)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, file + "?playback=true");
                request.Headers.Range = new(0, 31);
                var response = await c.SendAsync(request, Ct);
                Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
                Assert.Equal(32, (await response.Content.ReadAsByteArrayAsync(Ct)).Length);
            }
        }
        if (Environment.GetEnvironmentVariable("OC_REPORT_DIR") is string dir)
            await File.WriteAllLinesAsync(Path.Combine(dir, "processing.log"), report, Ct);
        using var scope = app.Services.CreateScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<StorageMaintenance>();
        Assert.Equal(0, await maintenance.Missing(0, Ct));
        var pending = (await (await c.PostAsJsonAsync(url, uploads[..1], Ct)).Content.ReadFromJsonAsync<UploadState[]>(Ct))!.Single();
        (await c.DeleteAsync(url + "/" + pending.Id, Ct)).EnsureSuccessStatusCode();
        Assert.True(await maintenance.Sweep(Ct) >= 1);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(url + "/" + pending.Id, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await c.PostAsJsonAsync(url, new[] { uploads[0] with { Size = 25_000_001 } }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, Enumerable.Repeat(uploads[0], 21), Ct)).StatusCode);
    }
}
