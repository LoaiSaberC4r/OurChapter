using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OurChapter.Application;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Persistence;
using System.Net;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task ExpiredLeaseCanBeReclaimedAndTerminalFailureIsDurable()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var broken = new Job
        {
            Kind = "unregistered-test",
            Target = Guid.NewGuid(),
            Due = DateTimeOffset.UnixEpoch,
            UserId = Guid.NewGuid(),
            Attempts = 4,
            Lease = Guid.NewGuid()
        };
        db.Jobs.Add(broken);
        await db.SaveChangesAsync(Ct);
        var id = broken.Id;
        db.ChangeTracker.Clear();
        Assert.True(await scope.ServiceProvider.GetRequiredService<JobPump>().Once(Ct));
        var failed = await db.Jobs.SingleAsync(x => x.Id == id, Ct);
        Assert.True(failed.Failed);
        Assert.Equal(5, failed.Attempts);
        Assert.Null(failed.Lease);
    }
    [Fact]
    public async Task AnonymousErrorsHaveStableCodesAndCorrelation()
    {
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ar");
        var response = await client.GetAsync(Api + "qr/" + Guid.NewGuid(), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("http.401", json.RootElement.GetProperty("code").GetString());
        Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(), json.RootElement.GetProperty("traceId").GetString());
        Assert.Contains("الدخول", json.RootElement.GetProperty("title").GetString());
    }
}
