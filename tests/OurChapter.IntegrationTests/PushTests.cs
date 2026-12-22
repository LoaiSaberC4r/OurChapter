using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using OurChapter.Infrastructure.Journey;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace OurChapter.IntegrationTests;

public sealed class PushTests
{
    internal sealed class Provider : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<string> Paths { get; } = [];
        public Func<string, HttpStatusCode>? Respond { get; init; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("push.example.test", request.RequestUri!.Host);
            Assert.Equal("vapid", request.Headers.Authorization!.Scheme.ToLowerInvariant());
            Assert.Contains("aes128gcm", request.Content!.Headers.ContentEncoding);
            var payload = await request.Content.ReadAsByteArrayAsync(ct);
            Assert.True(payload.Length > 100);
            Assert.DoesNotContain("notification", Encoding.UTF8.GetString(payload));
            var path = request.RequestUri.AbsolutePath;
            Paths.Add(path);
            return new(Respond?.Invoke(path) ?? (Calls == 1 ? HttpStatusCode.Created : HttpStatusCode.Gone));
        }
    }
    [Fact]
    public async Task VapidUsesEncryptedProviderRequestsAndHandlesExpiredSubscriptions()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var recipient = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        static string Point(ECPoint point) => Base64UrlEncoder.Encode(new byte[] { 4 }.Concat(point.X!).Concat(point.Y!).ToArray());
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Push:AllowedHosts:0"] = "push.example.test", ["Push:Subject"] = "mailto:test@example.test",
            ["Push:PrivateKey"] = Base64UrlEncoder.Encode(signer.ExportParameters(true).D!),
            ["Push:PublicKey"] = Point(signer.ExportParameters(false).Q)
        }).Build();
        var provider = new Provider();
        using var client = new HttpClient(provider);
        var transport = new PushTransport(client, config);
        var device = new Application.Journey.Subscribe("https://push.example.test/subscription",
            Point(recipient.ExportParameters(false).Q), Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(16)));
        var ct = TestContext.Current.CancellationToken;
        Assert.True(await transport.Deliver(device, "notification", ct));
        Assert.False(await transport.Deliver(device, "notification", ct));
        await Assert.ThrowsAsync<Domain.Rule>(() => transport.Deliver(device with { Endpoint = "https://elsewhere.example.test" }, "notification", ct));
        Assert.Equal(2, provider.Calls);
    }
}
