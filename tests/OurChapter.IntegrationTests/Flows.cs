using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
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
    public async Task Startup()
    {
        using var client = app.CreateClient();
        foreach (var path in new[] { "/health/live", "/health/ready", "/openapi/v1.json" })
            (await client.GetAsync(path, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account", Ct)).StatusCode);
        if (Environment.GetEnvironmentVariable("OC_OPENAPI") is string output)
            await File.WriteAllTextAsync(output, await client.GetStringAsync("/openapi/v1.json", Ct), Ct);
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
