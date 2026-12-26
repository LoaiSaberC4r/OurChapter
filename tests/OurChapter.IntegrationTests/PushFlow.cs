using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using OurChapter.Application;
using OurChapter.Application.Journey;
using OurChapter.Domain;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Journey;
using OurChapter.Infrastructure.Persistence;
using System.Net.Http.Json;
using System.Security.Cryptography;
namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Theory]
    [InlineData("consent")]
    [InlineData("retry")]
    [InlineData("withdraw")]
    [InlineData("gone")]
    public async Task PushConsentAndWorkerRespectOptOut(string action)
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var recipient = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        static string Point(ECPoint q) => Base64UrlEncoder.Encode(new byte[] { 4 }.Concat(q.X!).Concat(q.Y!).ToArray());
        var rejected = 0;
        var provider = new PushTests.Provider
        {
            Respond = path => path == "/offline" && action == "gone"
                ? System.Net.HttpStatusCode.Gone
                : path == "/offline" && rejected++ == 0
                ? System.Net.HttpStatusCode.ServiceUnavailable : System.Net.HttpStatusCode.Created
        };
        using var http = new HttpClient(provider);
        await using var host = app.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Push:AllowedHosts:0", "push.example.test");
            builder.UseSetting("Push:Subject", "mailto:test@example.test");
            builder.UseSetting("Push:PublicKey", Point(signer.ExportParameters(false).Q));
            builder.UseSetting("Push:PrivateKey", Base64UrlEncoder.Encode(signer.ExportParameters(true).D!));
            builder.ConfigureServices(s => s.AddSingleton(sp => new PushTransport(http, sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>())));
        });
        using var c = host.CreateClient();
        var (_, tokens) = await SignedIn(Address(), c);
        var input = new Subscribe("https://push.example.test/subscription?device=" + Guid.NewGuid(), Point(recipient.ExportParameters(false).Q),
            Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(16)));
        async Task Drain()
        {
            for (var i = 0; i < 120; i++)
            {
                using var turn = host.Services.CreateScope();
                if (!await turn.ServiceProvider.GetRequiredService<JobPump>().Once(Ct)) return;
            }
        }
        await Drain();
        var added = await Create(c, "notifications/push", input);
        Assert.Equal(added.Id, (await Create(c, "notifications/push", input)).Id);
        var renewed = input with { Auth = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(16)) };
        Assert.Equal(added.Id, (await Create(c, "notifications/push/reconcile", renewed)).Id);
        using var stranger = host.CreateClient();
        await SignedIn(Address(), stranger);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync(Api + "notifications/push/reconcile", input, Ct)).StatusCode);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var user = await db.Sessions.Where(s => s.Id == tokens.SessionId).Select(s => s.UserId).SingleAsync(Ct);
        async Task Alert()
        {
            db.Notices.Add(new Notice { UserId = user, Kind = "security", Source = Guid.NewGuid(), At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
            await Drain();
        }
        if (action != "consent")
        {
            var offline = await Create(c, "notifications/push", input with { Endpoint = "https://push.example.test/offline?device=" + Guid.NewGuid() });
            await Alert();
            Assert.Equal(1, provider.Paths.Count(p => p == "/subscription"));
            if (action == "gone")
            {
                Assert.False(await db.Set<Subscription>().AnyAsync(x => x.Id == offline.Id, Ct));
                Assert.True(await db.Set<Subscription>().AnyAsync(x => x.Id == added.Id, Ct));
                Assert.False(await db.Set<PushAttempt>().AnyAsync(x => x.UserId == user, Ct));
                return;
            }
            var attempt = await db.Set<PushAttempt>().AsNoTracking().SingleAsync(x => x.UserId == user, Ct);
            Assert.Equal(offline.Id, attempt.Device);
            if (action == "withdraw")
                (await c.DeleteAsync(Api + "notifications/push/" + offline.Id, Ct)).EnsureSuccessStatusCode();
            await Prioritize(db, attempt.Id);
            await Drain();
            Assert.False(await db.Set<PushAttempt>().AnyAsync(x => x.UserId == user, Ct));
            Assert.Equal(1, provider.Paths.Count(p => p == "/subscription"));
            Assert.Equal(action == "retry" ? 2 : 1, provider.Paths.Count(p => p == "/offline"));
            Assert.True(await db.Jobs.AnyAsync(j => j.Target == attempt.Id && j.Attempts == 2 && j.Done, Ct));
            (await c.DeleteAsync(Api + "notifications/push/" + added.Id, Ct)).EnsureSuccessStatusCode();
            (await c.DeleteAsync(Api + "notifications/push/" + offline.Id, Ct)).EnsureSuccessStatusCode();
            return;
        }
        await Alert();
        Assert.Equal(1, provider.Calls);
        (await c.DeleteAsync(Api + "notifications/push/" + added.Id, Ct)).EnsureSuccessStatusCode();
        await Alert();
        Assert.Equal(1, provider.Calls);
    }
}
