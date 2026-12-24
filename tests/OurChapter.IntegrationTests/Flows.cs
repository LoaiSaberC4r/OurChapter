using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using OurChapter.Infrastructure.Media;
using OurChapter.Application.Library;
using OurChapter.Application.Accounts;
namespace OurChapter.IntegrationTests;

[Trait("Category", "SqlServerIntegration")]
public sealed partial class Flows(SqlFixture app) : IClassFixture<SqlFixture>, IAsyncDisposable
{
    // Isolate rate limits between test cases while partners use the same API instance.
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>? hostForTest;
    private HttpClient FreshClient() => (hostForTest ??= app.WithWebHostBuilder(_ => { })).CreateClient();
    public ValueTask DisposeAsync() => hostForTest?.DisposeAsync() ?? ValueTask.CompletedTask;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private static string Address() => Guid.NewGuid().ToString("N") + "@example.test";
    private async Task<(HttpClient Client, AuthPair Tokens)> SignedIn(string email, HttpClient? existing = null)
    {
        var client = existing ?? app.CreateClient();
        (await client.PostAsJsonAsync("/api/v1/auth/register", new Register(email, password), Ct)).EnsureSuccessStatusCode();
        var proof = new Proof(email, (await app.LastMessage(email)).Split(' ').Last());
        (await client.PostAsJsonAsync("/api/v1/auth/verify/confirm", proof, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/verify/confirm", proof, Ct)).StatusCode);
        var result = await client.PostAsJsonAsync("/api/v1/auth/login", new Login(email, password), Ct);
        var pair = (await result.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AuthPair>(Ct))!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", pair.AccessToken);
        return (client, pair);
    }
    [Fact]
    public async Task VolumeRegistrationControlsBothStagingAndAuthorizedStreams()
    {
        var root = Path.Combine(app.Root, "alternate");
        var volume = new PrivateStorage(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Storage:Root"] = root }).Build());
        await using var alternative = app.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IPrivateVolume>(volume)));
        var objects = alternative.Services.GetRequiredService<IObjects>();
        Assert.Same(volume, objects);
        var (key, _) = await objects.WriteChunk(new MemoryStream([1, 2, 3]), 3, Ct);
        Assert.True(File.Exists(Path.Combine(root, $"{key:N}.part")));
        Assert.False(File.Exists(Path.Combine(app.Root, $"{key:N}.part")));
        await using (var input = objects.Read(key, "part")) Assert.Equal(3, input.Length);
        objects.Remove(key, "part");
        Assert.Empty(Directory.EnumerateFiles(root));
    }

    [Fact]
    public async Task Startup()
    {
        using var client = app.CreateClient();
        foreach (var path in new[] { "/health/live", "/health/ready", "/openapi/v1.json" })
            (await client.GetAsync(path, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account", Ct)).StatusCode);
        var json = await client.GetStringAsync("/openapi/v1.json", Ct);
        if (Environment.GetEnvironmentVariable("OC_OPENAPI") is string output)
            await File.WriteAllTextAsync(output, json, Ct);
        using var document = JsonDocument.Parse(json);
        var spec = document.RootElement.GetProperty("paths").EnumerateObject().SelectMany(p =>
            p.Value.EnumerateObject().Select(v => v.Name.ToUpperInvariant() + " " + p.Name.TrimEnd('/'))).ToArray();
        var routes = new List<string>();
        var anonymous = new List<string>();
        foreach (var endpoint in app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var raw = endpoint.RoutePattern.RawText;
            if (raw == null || !raw.StartsWith(Api, StringComparison.Ordinal) || raw.StartsWith(Api + "live", StringComparison.Ordinal)) continue;
            Assert.NotNull(endpoint.Metadata.GetMetadata<IAuthorizeData>());
            var route = Regex.Replace(raw.TrimEnd('/'), @":[^}]+", "");
            foreach (var verb in endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods)
            {
                routes.Add(verb + " " + route);
                if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null) anonymous.Add(verb + " " + route);
            }
        }
        Assert.Equal(203, routes.Distinct().Count());
        Assert.Equal(routes.Order(), spec.Order());
        var paths = document.RootElement.GetProperty("paths");
        foreach (var path in paths.EnumerateObject())
            foreach (var verb in path.Value.EnumerateObject())
            {
                var key = verb.Name.ToUpperInvariant() + " " + path.Name.TrimEnd('/');
                Assert.Equal(!anonymous.Contains(key), verb.Value.TryGetProperty("security", out var schemes)
                    && schemes[0].TryGetProperty("Bearer", out _));
            }
        Assert.True(paths.GetProperty(Api + "exports/{id}/download").GetProperty("get").GetProperty("responses")
            .GetProperty("206").GetProperty("content").TryGetProperty("application/pdf", out _));
        Assert.Equal(new[] { "login", "refresh", "register", "reset/confirm", "reset/request", "verify/confirm", "verify/request" }
            .Select(path => "POST " + Api + "auth/" + path), anonymous.Order(StringComparer.Ordinal));
    }
    [Fact]
    public async Task EnrolmentRejectsWrongPasswordAndInvalidCodeThenRevocationIsImmediate()
    {
        var (client, pair) = await SignedIn(Address());
        var badPassword = await client.PostAsJsonAsync(Api + "account/setup", new Credentials(password + "wrong"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, badPassword.StatusCode);
        (await client.PostAsJsonAsync(Api + "account/setup", new Credentials(password), Ct)).EnsureSuccessStatusCode();
        var invalid = await client.PostAsJsonAsync(Api + "account/enable", new Credentials(password, Code: "invalid"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.False((await client.GetFromJsonAsync<Profile>(Api + "account", Ct))!.TwoFactor);
        (await client.DeleteAsync(Api + "account/sessions/" + pair.SessionId, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Api + "account", Ct)).StatusCode);
    }

    [Fact]
    public async Task ReuseRevokesTheWholeSession()
    {
        var (client, pair) = await SignedIn(Address());
        (await client.GetAsync("/api/v1/account", Ct)).EnsureSuccessStatusCode();
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync("/api/v1/auth/refresh", new Rotate(pair.RefreshToken), Ct)));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Unauthorized);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account", Ct)).StatusCode);
    }
    [Fact]
    public async Task ResetIsSingleUseAndRevokesAccess()
    {
        var email = Address();
        var (client, _) = await SignedIn(email);
        (await client.PostAsJsonAsync("/api/v1/auth/reset/request", new SendCode(email), Ct)).EnsureSuccessStatusCode();
        var proof = new Proof(email, (await app.LastMessage(email)).Split(' ').Last(), password + "new");
        (await client.PostAsJsonAsync("/api/v1/auth/reset/confirm", proof, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/reset/confirm", proof, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account", Ct)).StatusCode);
    }
}
