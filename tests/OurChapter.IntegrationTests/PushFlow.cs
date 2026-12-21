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
    [Fact]
    public async Task PushConsentAndWorkerRespectOptOut()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var recipient = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        static string Point(ECPoint q) => Base64UrlEncoder.Encode(new byte[] { 4 }.Concat(q.X!).Concat(q.Y!).ToArray());
        var provider = new PushTests.Provider();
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
        var input = new Subscribe("https://push.example.test/subscription", Point(recipient.ExportParameters(false).Q),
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
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        var user = await db.Sessions.Where(s => s.Id == tokens.SessionId).Select(s => s.UserId).SingleAsync(Ct);
        async Task Alert()
        {
            db.Notices.Add(new Notice { UserId = user, Kind = "security", Source = Guid.NewGuid(), At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
            await Drain();
        }
        await Alert();
        Assert.Equal(1, provider.Calls);
        (await c.DeleteAsync(Api + "notifications/push/" + added.Id, Ct)).EnsureSuccessStatusCode();
        await Alert();
        Assert.Equal(1, provider.Calls);
    }
}
