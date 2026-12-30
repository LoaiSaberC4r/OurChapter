using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OurChapter.Application.Accounts;
using OurChapter.Application.Library;
using OurChapter.Application.Publishing;
using OurChapter.Domain;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Email;
using OurChapter.Infrastructure.Options;
using OurChapter.Infrastructure.Persistence;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task MediaListHandlesMaxDateAndOptimizedSearch()
    {
        using var c = FreshClient();
        var (_, photo, _) = await WithMemory(c);
        var textBytes = Encoding.UTF8.GetBytes("Phase 02 date max value and search test.");
        var textId = await UploadBytes(c, textBytes, "text/plain");
        await ProcessJobs();

        // DateOnly.MaxValue (9999-12-31) must succeed without AddDays(1) overflow
        var maxDateItems = await c.GetFromJsonAsync<AssetInfo[]>(Api + "media?until=9999-12-31&scope=shared", Ct);
        Assert.NotNull(maxDateItems);
        Assert.Contains(maxDateItems!, x => x.Id == photo);
        Assert.Contains(maxDateItems!, x => x.Id == textId);

        // Inverted range returns 400
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync(Api + "media?from=2026-05-01&until=2026-04-01", Ct)).StatusCode);

        // Exact GUID search works without full-table string conversion
        var byGuid = await c.GetFromJsonAsync<AssetInfo[]>(Api + $"media?search={textId}&scope=shared", Ct);
        Assert.Equal(textId, Assert.Single(byGuid!).Id);

        // Arabic and English search aliases
        var arabicPhotos = await c.GetFromJsonAsync<AssetInfo[]>(Api + "media?search=" + Uri.EscapeDataString("صورة") + "&scope=shared", Ct);
        Assert.Contains(arabicPhotos!, x => x.Id == photo);
        Assert.DoesNotContain(arabicPhotos!, x => x.Id == textId);

        var textSearch = await c.GetFromJsonAsync<AssetInfo[]>(Api + "media?search=text/plain&scope=shared", Ct);
        Assert.Equal(textId, Assert.Single(textSearch!).Id);
    }

    [Fact]
    public async Task StorageQuotaRejectsUploadsWhenCapacityIsInsufficient()
    {
        await using var limited = app.WithWebHostBuilder(b => b.UseSetting("Storage:QuotaBytes", "100"));
        using var client = limited.CreateClient();
        await SignedIn(Address(), client);
        var res = await client.PostAsJsonAsync(Api + "media/uploads", new[] { new Upload("personal", "text/plain", 256) }, Ct);
        Assert.Equal((HttpStatusCode)507, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync(Ct);
        Assert.Contains("storage.quota", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmbeddedWorkerProcessesJobsAndRecoversAfterRestart()
    {
        var dbCs = app.Services.GetRequiredService<IConfiguration>().GetConnectionString("Database")!;
        using var c = FreshClient();
        await SignedIn(Address(), c);

        // First embedded host processes a durable upload job automatically
        var payload1 = Encoding.UTF8.GetBytes("Embedded worker processing check 1.");
        var upload1 = Assert.Single((await (await c.PostAsJsonAsync(Api + "media/uploads",
            new[] { new Upload("personal", "text/plain", payload1.Length) }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!);
        using (var content = new ByteArrayContent(payload1))
            (await c.PutAsync(Api + $"media/uploads/{upload1.Id}?offset=0", content, Ct)).EnsureSuccessStatusCode();

        await using (var embedded1 = app.WithWebHostBuilder(b =>
        {
            b.UseSetting("Worker:Mode", "Embedded");
            b.UseSetting("Worker:Profile", "LowResource");
            b.UseSetting("Worker:MinPollIntervalMs", "150");
            b.UseSetting("Worker:MaxPollIntervalMs", "500");
            b.UseSetting("EmailOutbox:Enabled", "false");
        }))
        {
            _ = embedded1.CreateClient();
            var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
            UploadState? state = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                state = await c.GetFromJsonAsync<UploadState>(Api + "media/uploads/" + upload1.Id, Ct);
                if (state?.State == "ready") break;
                await Task.Delay(200, Ct);
            }
            Assert.Equal("ready", state?.State);
            // Verify no duplicate JobWorkerService registrations
            Assert.Single(embedded1.Services.GetServices<IHostedService>(), s => s.GetType().Name == "JobWorkerService");
        }

        // Enqueue a second job while no worker is running, then start a fresh embedded host (simulating IIS recycle)
        var payload2 = Encoding.UTF8.GetBytes("Embedded worker restart recovery check 2.");
        var upload2 = Assert.Single((await (await c.PostAsJsonAsync(Api + "media/uploads",
            new[] { new Upload("personal", "text/plain", payload2.Length) }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!);
        using (var content = new ByteArrayContent(payload2))
            (await c.PutAsync(Api + $"media/uploads/{upload2.Id}?offset=0", content, Ct)).EnsureSuccessStatusCode();

        await using var embedded2 = app.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Database", dbCs);
            b.UseSetting("Worker:Mode", "Embedded");
            b.UseSetting("Worker:Profile", "LowResource");
            b.UseSetting("Worker:MinPollIntervalMs", "150");
            b.UseSetting("Worker:MaxPollIntervalMs", "500");
            b.UseSetting("EmailOutbox:Enabled", "false");
        });
        _ = embedded2.CreateClient();
        var deadline2 = DateTimeOffset.UtcNow.AddSeconds(20);
        UploadState? state2 = null;
        while (DateTimeOffset.UtcNow < deadline2)
        {
            state2 = await c.GetFromJsonAsync<UploadState>(Api + "media/uploads/" + upload2.Id, Ct);
            if (state2?.State == "ready") break;
            await Task.Delay(200, Ct);
        }
        Assert.Equal("ready", state2?.State);
    }

    [Fact]
    public async Task ProviderManagedBackupModeRejectsSqlBackupHonestly()
    {
        await using var hosted = app.WithWebHostBuilder(b => b.UseSetting("Backup:Mode", "ProviderManaged"));
        using var admin = hosted.CreateClient();
        await SignedIn(Address(), admin);
        var profile = (await admin.GetFromJsonAsync<Profile>(Api + "account", Ct))!;
        using (var scope = hosted.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
            db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = profile.Id, ClaimType = "permission", ClaimValue = "backup.manage" });
            await db.SaveChangesAsync(Ct);
        }
        var res = await admin.PostAsync(Api + $"admin/backups?operation={Guid.NewGuid()}", null, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("backup.provider_managed", await res.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeploymentSecurityValidatesHostingGuardsWithoutClamAv()
    {
        var scratch = Directory.CreateTempSubdirectory("oc-dp-test-");
        try
        {
            var pfxPath = Path.Combine(scratch.FullName, "dp.pfx");
            const string pfxPassword = "TestPfxPassword!2026";
            using (var rsa = RSA.Create(2048))
            {
                var req = new CertificateRequest("CN=OurChapter-Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
                await File.WriteAllBytesAsync(pfxPath, cert.Export(X509ContentType.Pfx, pfxPassword), Ct);
            }

            var contentRoot = Directory.CreateDirectory(Path.Combine(scratch.FullName, "site")).FullName;
            var wwwrootStorage = Directory.CreateDirectory(Path.Combine(contentRoot, "wwwroot", "private")).FullName;
            var keysDir = Directory.CreateDirectory(Path.Combine(scratch.FullName, "keys")).FullName;
            var goodStorage = Directory.CreateDirectory(Path.Combine(scratch.FullName, "storage")).FullName;

            var baseConfig = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = app.Services.GetRequiredService<IConfiguration>().GetConnectionString("Database"),
                ["Security:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
                ["Storage:Root"] = wwwrootStorage,
                ["Storage:EncryptedVolumes"] = "false",
                ["Keys:Path"] = keysDir,
                ["Keys:CertificatePath"] = pfxPath,
                ["Keys:CertificatePassword"] = pfxPassword,
                ["PublicOrigin"] = "http://192.168.1.10",
                ["Hosting:RequireHttps"] = "false",
                ["Backup:Mode"] = "ProviderManaged",
                ["EmailOutbox:Enabled"] = "false"
            };

            // Rejects private storage inside wwwroot
            using (var host = Host.CreateDefaultBuilder()
                .UseEnvironment("Production")
                .UseContentRoot(contentRoot)
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(baseConfig))
                .ConfigureServices((ctx, s) => s.AddBackend(ctx.Configuration, worker: true))
                .Build())
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
                Assert.Contains("wwwroot", ex.Message, StringComparison.OrdinalIgnoreCase);
            }

            // Accepts Production startup without SQL TDE, ProviderManaged confirmation, SQL Encrypt=True, or EncryptedVolumes=true
            baseConfig["Storage:Root"] = goodStorage;
            using (var host = Host.CreateDefaultBuilder()
                .UseEnvironment("Production")
                .UseContentRoot(contentRoot)
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(baseConfig))
                .ConfigureServices((ctx, s) => s.AddBackend(ctx.Configuration, worker: true))
                .Build())
            {
                await host.StartAsync(Ct);
                await host.StopAsync(Ct);
            }

            // Rejects HTTP PublicOrigin when Hosting:RequireHttps=true
            baseConfig["Hosting:RequireHttps"] = "true";
            using (var host = Host.CreateDefaultBuilder()
                .UseEnvironment("Production")
                .UseContentRoot(contentRoot)
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(baseConfig))
                .ConfigureServices((ctx, s) => s.AddBackend(ctx.Configuration, worker: true))
                .Build())
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
                Assert.Contains("HTTPS", ex.Message, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            scratch.Delete(true);
        }
    }

    [Fact]
    public async Task AutomaticDatabaseMigrationsRespectConfigurationAndFailClosed()
    {
        var baseCs = app.Services.GetRequiredService<IConfiguration>().GetConnectionString("Database")!;
        var disposableDb = "OC_AutoMig_" + Guid.NewGuid().ToString("N");
        var disposableCs = new SqlConnectionStringBuilder(baseCs) { InitialCatalog = disposableDb }.ConnectionString;
        var scratch = Directory.CreateTempSubdirectory("oc-mig-test-");
        try
        {
            var pfxPath = Path.Combine(scratch.FullName, "dp.pfx");
            const string pfxPassword = "TestPfxPassword!2026";
            using (var rsa = RSA.Create(2048))
            {
                var req = new CertificateRequest("CN=OurChapter-Mig-Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
                await File.WriteAllBytesAsync(pfxPath, cert.Export(X509ContentType.Pfx, pfxPassword), Ct);
            }

            // Disabled: skips migration and does not create missing database
            await using (var disabledHost = app.WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Production");
                b.UseSetting("ConnectionStrings:Database", disposableCs);
                b.UseSetting("DatabaseInitialization:ApplyMigrationsOnStartup", "false");
                b.UseSetting("Keys:CertificatePath", pfxPath);
                b.UseSetting("Keys:CertificatePassword", pfxPassword);
                b.UseSetting("PublicOrigin", "http://localhost:5188");
                b.UseSetting("Hosting:RequireHttps", "false");
                b.UseSetting("Backup:Mode", "ProviderManaged");
                b.UseSetting("Tools:ChromiumPath", "");
                b.UseSetting("Rendering:Browser", "");
            }))
            {
                using var client = disabledHost.CreateClient();
                await using var scope = disabledHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.False(await db.Database.CanConnectAsync(Ct));
            }

            // Enabled in Production: creates database and applies all pending migrations
            string[] appliedFirst;
            await using (var enabledHost = app.WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Production");
                b.UseSetting("ConnectionStrings:Database", disposableCs);
                b.UseSetting("DatabaseInitialization:ApplyMigrationsOnStartup", "true");
                b.UseSetting("Keys:CertificatePath", pfxPath);
                b.UseSetting("Keys:CertificatePassword", pfxPassword);
                b.UseSetting("PublicOrigin", "http://localhost:5188");
                b.UseSetting("Hosting:RequireHttps", "false");
                b.UseSetting("Backup:Mode", "ProviderManaged");
                b.UseSetting("Tools:ChromiumPath", "");
                b.UseSetting("Rendering:Browser", "");
            }))
            {
                using var client = enabledHost.CreateClient();
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);
                await using var scope = enabledHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.True(await db.Database.CanConnectAsync(Ct));
                Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
                appliedFirst = (await db.Database.GetAppliedMigrationsAsync(Ct)).ToArray();
                Assert.NotEmpty(appliedFirst);
            }

            // Restart with enabled migrations: safe idempotent no-op
            await using (var restartHost = app.WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Production");
                b.UseSetting("ConnectionStrings:Database", disposableCs);
                b.UseSetting("DatabaseInitialization:ApplyMigrationsOnStartup", "true");
                b.UseSetting("Keys:CertificatePath", pfxPath);
                b.UseSetting("Keys:CertificatePassword", pfxPassword);
                b.UseSetting("PublicOrigin", "http://localhost:5188");
                b.UseSetting("Hosting:RequireHttps", "false");
                b.UseSetting("Backup:Mode", "ProviderManaged");
                b.UseSetting("Tools:ChromiumPath", "");
                b.UseSetting("Rendering:Browser", "");
            }))
            {
                using var client = restartHost.CreateClient();
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);
                await using var scope = restartHost.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
                Assert.Equal(appliedFirst, (await db.Database.GetAppliedMigrationsAsync(Ct)).ToArray());
            }

            // Migration failure stops startup
            const string unreachableCs = "Server=127.0.0.1,1;Database=OC_Unreachable;User Id=sa;Password=Invalid!123;Connect Timeout=1;Encrypt=False";
            await using (var failingHost = app.WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Development");
                b.UseSetting("ConnectionStrings:Database", unreachableCs);
                b.UseSetting("DatabaseInitialization:ApplyMigrationsOnStartup", "true");
            }))
            {
                Assert.ThrowsAny<Exception>(() => failingHost.CreateClient());
            }
        }
        finally
        {
            try
            {
                await using var cleanupDb = new OurChapterDbContext(
                    new DbContextOptionsBuilder<OurChapterDbContext>().UseSqlServer(disposableCs).Options);
                await cleanupDb.Database.EnsureDeletedAsync(CancellationToken.None);
            }
            catch { }
            scratch.Delete(true);
        }
    }

    [Fact]
    public async Task HttpPublicOriginSupportsInternalQrAndInvitationsWhenHttpsIsOptional()
    {
        var qrId = Guid.NewGuid();
        const string httpOrigin = "http://192.168.1.10";

        await using (var httpHost = app.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hosting:RequireHttps", "false");
            b.UseSetting("PublicOrigin", httpOrigin);
        }))
        {
            using var scope = httpHost.Services.CreateScope();
            var encoder = scope.ServiceProvider.GetRequiredService<IQrEncoder>();
            using var png = encoder.Encode(qrId, 6, null);
            var header = new byte[8];
            Assert.Equal(8, await png.ReadAsync(header, Ct));
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, header);

            var secrets = scope.ServiceProvider.GetRequiredService<ISecrets>();
            Assert.Equal(httpOrigin + "/invite#token=abc123", secrets.InvitationLink("abc123"));
        }

        Assert.True(PublicOriginPolicy.TryValidate(httpOrigin, requireHttps: false, out _));
        Assert.False(PublicOriginPolicy.TryValidate(httpOrigin, requireHttps: true, out _));
        Assert.False(PublicOriginPolicy.TryValidate("http://user:pass@192.168.1.10", requireHttps: false, out _));
        Assert.False(PublicOriginPolicy.TryValidate("javascript:alert(1)", requireHttps: false, out _));

        // Direct encoder and invitation link reject HTTP when Hosting:RequireHttps=true
        await using var httpsOnlyHost = app.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hosting:RequireHttps", "true");
            b.UseSetting("PublicOrigin", "https://example.test");
        });
        var strictConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hosting:RequireHttps"] = "true",
            ["PublicOrigin"] = httpOrigin
        }).Build();
        Assert.False(PublicOriginPolicy.TryValidate(strictConfig, out _));
        using (var scope = httpsOnlyHost.Services.CreateScope())
        {
            var secrets = scope.ServiceProvider.GetRequiredService<ISecrets>();
            Assert.Equal("https://example.test/invite#token=xyz", secrets.InvitationLink("xyz"));
        }
    }

    [Fact]
    public async Task SwaggerUiIsAvailableInDevelopmentAndUnavailableInProduction()
    {
        var webRoot = Directory.CreateTempSubdirectory("oc-swagger-root-");
        var scratch = Directory.CreateTempSubdirectory("oc-swagger-dp-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<!doctype html><html><body>OurChapter SPA</body></html>", Ct);

            // Development with default EnableSwaggerUI=true (and SPA enabled)
            await using (var devHost = app.WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Development");
                b.UseWebRoot(webRoot.FullName);
                b.UseSetting("OpenApi:EnableSwaggerUI", "true");
            }))
            {
                using var client = devHost.CreateClient(new() { AllowAutoRedirect = false });
                var redirect = await client.GetAsync("/swagger", Ct);
                Assert.Equal(HttpStatusCode.MovedPermanently, redirect.StatusCode);

                var htmlRes = await client.GetAsync("/swagger/index.html", Ct);
                Assert.Equal(HttpStatusCode.OK, htmlRes.StatusCode);
                var html = await htmlRes.Content.ReadAsStringAsync(Ct);
                Assert.Contains("OurChapter API Documentation", html, StringComparison.Ordinal);
                Assert.DoesNotContain("OurChapter SPA", html, StringComparison.Ordinal);

                var indexJsRes = await client.GetAsync("/swagger/index.js", Ct);
                Assert.Equal(HttpStatusCode.OK, indexJsRes.StatusCode);
                var indexJs = await indexJsRes.Content.ReadAsStringAsync(Ct);
                Assert.Contains("/openapi/v1.json", indexJs, StringComparison.Ordinal);
                Assert.Contains("\"tryItOutEnabled\":true", indexJs, StringComparison.Ordinal);
                Assert.Contains("\"displayRequestDuration\":true", indexJs, StringComparison.Ordinal);
                Assert.Contains("\"deepLinking\":true", indexJs, StringComparison.Ordinal);
                Assert.Contains("\"docExpansion\":\"none\"", indexJs, StringComparison.Ordinal);

                var cssRes = await client.GetAsync("/swagger/swagger-ui.css", Ct);
                Assert.Equal(HttpStatusCode.OK, cssRes.StatusCode);
                var jsRes = await client.GetAsync("/swagger/swagger-ui-bundle.js", Ct);
                Assert.Equal(HttpStatusCode.OK, jsRes.StatusCode);
                var openApiRes = await client.GetAsync("/openapi/v1.json", Ct);
                Assert.Equal(HttpStatusCode.OK, openApiRes.StatusCode);
            }

            // Development with EnableSwaggerUI=false returns 404 (not SPA HTML)
            await using (var devDisabledHost = app.WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Development");
                b.UseWebRoot(webRoot.FullName);
                b.UseSetting("OpenApi:EnableSwaggerUI", "false");
            }))
            {
                using var client = devDisabledHost.CreateClient(new() { AllowAutoRedirect = false });
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger", Ct)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/index.html", Ct)).StatusCode);
            }

            // Production with EnableSwaggerUI=true still returns 404 (not SPA HTML)
            var pfxPath = Path.Combine(scratch.FullName, "dp.pfx");
            const string pfxPassword = "TestPfxPassword!2026";
            using (var rsa = RSA.Create(2048))
            {
                var req = new CertificateRequest("CN=OurChapter-Swagger-Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
                await File.WriteAllBytesAsync(pfxPath, cert.Export(X509ContentType.Pfx, pfxPassword), Ct);
            }

            await using var prodHost = app.WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Production");
                b.UseWebRoot(webRoot.FullName);
                b.UseSetting("OpenApi:EnableSwaggerUI", "true");
                b.UseSetting("OpenApi:Enabled", "false");
                b.UseSetting("Hosting:RequireHttps", "false");
                b.UseSetting("Backup:Mode", "ProviderManaged");
                b.UseSetting("Keys:CertificatePath", pfxPath);
                b.UseSetting("Keys:CertificatePassword", pfxPassword);
                b.UseSetting("Tools:ChromiumPath", "");
                b.UseSetting("Rendering:Browser", "");
            });
            using var prodClient = prodHost.CreateClient(new() { AllowAutoRedirect = false });
            Assert.Equal(HttpStatusCode.NotFound, (await prodClient.GetAsync("/swagger", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await prodClient.GetAsync("/swagger/index.html", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await prodClient.GetAsync("/swagger/swagger-ui.css", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await prodClient.GetAsync("/openapi/v1.json", Ct)).StatusCode);
        }
        finally
        {
            webRoot.Delete(true);
            scratch.Delete(true);
        }
    }

    [Fact]
    public async Task EmailOutboxDeliversInvitationAndVerificationThroughLoopbackSmtp()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var receivedBodies = new List<string>();
        using var smtpCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var serverTask = Task.Run(async () =>
        {
            while (!smtpCts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(smtpCts.Token); }
                catch { break; }
                using (client)
                await using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                await using (var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" })
                {
                    await writer.WriteLineAsync("220 localhost ESMTP test");
                    var dataMode = false;
                    var sb = new StringBuilder();
                    while (await reader.ReadLineAsync(smtpCts.Token) is string line)
                    {
                        if (dataMode)
                        {
                            if (line == ".")
                            {
                                lock (receivedBodies) receivedBodies.Add(sb.ToString());
                                sb.Clear();
                                dataMode = false;
                                await writer.WriteLineAsync("250 OK");
                            }
                            else sb.AppendLine(line);
                            continue;
                        }
                        if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase) || line.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
                            await writer.WriteLineAsync("250 localhost");
                        else if (line.StartsWith("MAIL FROM", StringComparison.OrdinalIgnoreCase) || line.StartsWith("RCPT TO", StringComparison.OrdinalIgnoreCase))
                            await writer.WriteLineAsync("250 OK");
                        else if (line.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                        {
                            dataMode = true;
                            await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                        }
                        else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                        {
                            await writer.WriteLineAsync("221 Bye");
                            break;
                        }
                        else await writer.WriteLineAsync("250 OK");
                    }
                }
            }
        }, CancellationToken.None);

        try
        {
            await using var smtpHost = app.WithWebHostBuilder(b =>
            {
                b.UseSetting("EmailOutbox:Enabled", "true");
                b.UseSetting("Smtp:Host", "127.0.0.1");
                b.UseSetting("Smtp:Port", port.ToString());
                b.UseSetting("Smtp:Security", "None");
                b.UseSetting("Smtp:From", "noreply@example.test");
            });
            using var founder = smtpHost.CreateClient();
            var (_, _, _) = await WithMemory(founder);
            var partnerEmail = Address();
            await Create(founder, "invitations", new Invite(partnerEmail));

            using (var scope = smtpHost.Services.CreateScope())
            {
                var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
                var sent = 0;
                for (var i = 0; i < 10; i++)
                {
                    var batch = await processor.ProcessBatchAsync(Ct);
                    sent += batch;
                    if (batch == 0) break;
                }
                Assert.True(sent >= 1);
            }

            lock (receivedBodies)
            {
                Assert.Contains(receivedBodies, b => b.Contains("/invite#token=", StringComparison.Ordinal));
            }
        }
        finally
        {
            await smtpCts.CancelAsync();
            listener.Stop();
            await serverTask;
        }
    }

    [Fact]
    public async Task SameOriginSpaFallbackServesIndexAndPreservesApiAndStaticErrors()
    {
        var webRoot = Directory.CreateTempSubdirectory("oc-spa-root-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<!doctype html><html><body>OurChapter SPA</body></html>", Ct);
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "app-config.json"), """{"apiBase":"/api/v1"}""", Ct);
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "appsettings.json"), "{}", Ct);
            await using var spaHost = app.WithWebHostBuilder(b => b.UseWebRoot(webRoot.FullName));
            using var client = spaHost.CreateClient();
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/appsettings.json", Ct)).StatusCode);

            var rootRes = await client.GetAsync("/", Ct);
            Assert.Equal(HttpStatusCode.OK, rootRes.StatusCode);
            Assert.Contains("OurChapter SPA", await rootRes.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            Assert.Contains("no-store", rootRes.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Equal("nosniff", rootRes.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", rootRes.Headers.GetValues("X-Frame-Options").Single());
            Assert.Contains("frame-ancestors 'none'", rootRes.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

            var deepRes = await client.GetAsync("/app/media", Ct);
            Assert.Equal(HttpStatusCode.OK, deepRes.StatusCode);
            Assert.Contains("OurChapter SPA", await deepRes.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            Assert.Contains("default-src 'self'", deepRes.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

            var cfgRes = await client.GetAsync("/app-config.json", Ct);
            Assert.Equal(HttpStatusCode.OK, cfgRes.StatusCode);
            Assert.Contains("no-store", cfgRes.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);

            var missingAsset = await client.GetAsync("/missing-bundle.js", Ct);
            Assert.Equal(HttpStatusCode.NotFound, missingAsset.StatusCode);

            var missingApi = await client.GetAsync("/api/v1/does-not-exist", Ct);
            Assert.Equal(HttpStatusCode.NotFound, missingApi.StatusCode);
            Assert.Contains("problem+json", missingApi.Content.Headers.ContentType?.MediaType ?? "", StringComparison.OrdinalIgnoreCase);

            var liveHealth = await client.GetAsync("/health/live", Ct);
            Assert.Equal(HttpStatusCode.OK, liveHealth.StatusCode);
        }
        finally
        {
            webRoot.Delete(true);
        }
    }

    [Fact]
    public async Task PrivateAppDataPathsAreBlockedFromDirectHttpAccessAndSpaFallback()
    {
        var contentRoot = Directory.CreateTempSubdirectory("oc-appdata-http-");
        try
        {
            var webRoot = Directory.CreateDirectory(Path.Combine(contentRoot.FullName, "wwwroot"));
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<!doctype html><html><body>OurChapter SPA</body></html>", Ct);

            const string sentinel = "PRIVATE-APPDATA-SENTINEL-DO-NOT-EXPOSE";
            var appDataFiles = new[]
            {
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Media", "example.txt"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Certificates", "ourchapter.pfx"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "DataProtection", "example.xml"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Tools", "FFmpeg", "ffmpeg.exe"),
                Path.Combine(webRoot.FullName, "App_Data", "accidental.txt")
            };
            foreach (var file in appDataFiles)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllTextAsync(file, sentinel, Ct);
            }

            await using var host = app.WithWebHostBuilder(b =>
            {
                b.UseContentRoot(contentRoot.FullName);
                b.UseWebRoot(webRoot.FullName);
                b.UseSetting("Cors:AllowedOrigins:0", "http://localhost:4200");
                b.UseSetting("Storage:Root", "App_Data/OurChapter/Media");
                b.UseSetting("Keys:Path", "App_Data/OurChapter/DataProtection");
                b.UseSetting("Spa:Enabled", "true");
            });
            using var client = host.CreateClient();

            foreach (var privateUrl in new[]
            {
                "/App_Data/OurChapter/Media/example.txt",
                "/App_Data/OurChapter/Certificates/ourchapter.pfx",
                "/App_Data/OurChapter/DataProtection/example.xml",
                "/App_Data/OurChapter/Tools/FFmpeg/ffmpeg.exe",
                "/App_Data/OurChapter/Media",
                "/app_data/OurChapter/Media/example.txt",
                "/App_Data/accidental.txt"
            })
            {
                var response = await client.GetAsync(privateUrl, Ct);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync(Ct);
                Assert.DoesNotContain(sentinel, body, StringComparison.Ordinal);
                Assert.DoesNotContain("OurChapter SPA", body, StringComparison.Ordinal);
            }

            // Normal SPA route remains functional
            var spaResponse = await client.GetAsync("/app/media", Ct);
            Assert.Equal(HttpStatusCode.OK, spaResponse.StatusCode);
            Assert.Contains("OurChapter SPA", await spaResponse.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
        finally
        {
            contentRoot.Delete(true);
        }
    }

    [Fact]
    public async Task MissingExternalToolsFailOnlyAffectedJobsAndLeaveApiHealthy()
    {
        var contentRoot = Directory.CreateTempSubdirectory("oc-missing-tools-");
        try
        {
            await using var isolatedHost = app.WithWebHostBuilder(b =>
            {
                b.UseContentRoot(contentRoot.FullName);
                b.UseSetting("Cors:AllowedOrigins:0", "http://localhost:4200");
                b.UseSetting("Tools:FfmpegPath", "App_Data/OurChapter/Tools/FFmpeg/ffmpeg.exe");
                b.UseSetting("Tools:FfprobePath", "App_Data/OurChapter/Tools/FFmpeg/ffprobe.exe");
                b.UseSetting("Tools:ChromiumPath", "App_Data/OurChapter/Tools/Chromium/chrome.exe");
                b.UseSetting("Tools:WorkingDirectory", "App_Data/OurChapter/Temp");
                b.UseSetting("Tools:ValidateOnStartup", "true");
                b.UseSetting("Rendering:Browser", "");
            });

            using var client = isolatedHost.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);

            var (_, photo, _) = await WithMemory(client);

            // 1. Media upload requiring FFprobe fails safely without completing asset or crashing API
            var pngBytes = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAIAAAAlC+aJAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAfUlEQVR4nNXOQQkAMAzAwAziX3KZiD5KTsE9GMokTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuIkTuK8Dmx9AL4B/CSASMgAAAAASUVORK5CYII=");
            var upload = Assert.Single((await (await client.PostAsJsonAsync(Api + "media/uploads",
                new[] { new Upload("shared", "image/png", pngBytes.Length) }, Ct))
                .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<UploadState[]>(Ct))!);
            using (var payload = new ByteArrayContent(pngBytes))
                (await client.PutAsync(Api + $"media/uploads/{upload.Id}?offset=0", payload, Ct)).EnsureSuccessStatusCode();

            using (var scope = isolatedHost.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var mediaJob = await db.Jobs.SingleAsync(j => j.Kind == "media" && j.Target == upload.Id, Ct);
                await Prioritize(db, upload.Id);

                Assert.True(await scope.ServiceProvider.GetRequiredService<JobPump>().Once(Ct));
                db.ChangeTracker.Clear();

                var updatedMediaJob = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == mediaJob.Id, Ct);
                Assert.False(updatedMediaJob.Done);
                Assert.Equal("job.failed", updatedMediaJob.Failure);
                Assert.True(await db.Chunks.AnyAsync(c => c.AssetId == upload.Id, Ct));
            }

            // 2. Derivative regeneration requiring FFmpeg fails safely and preserves original user media
            int photoVersion;
            using (var scope = isolatedHost.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                photoVersion = (await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking()
                    .SingleAsync(a => a.Id == photo, Ct)).Version;
            }
            var regen = await Create(client, $"media/{photo}/regenerate-derivatives?version={photoVersion}&operation={Guid.NewGuid()}", new { });

            using (var scope = isolatedHost.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var derivJob = await db.Jobs.SingleAsync(j => j.Kind == "derivatives" && j.Target == regen.Id, Ct);
                await Prioritize(db, regen.Id);

                Assert.True(await scope.ServiceProvider.GetRequiredService<JobPump>().Once(Ct));
                db.ChangeTracker.Clear();

                var updatedDerivJob = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == derivJob.Id, Ct);
                Assert.False(updatedDerivJob.Done);
                Assert.Equal("job.failed", updatedDerivJob.Failure);
            }
            Assert.NotEmpty(await client.GetByteArrayAsync(Api + $"media/{photo}?original=true", Ct));

            // 3. PDF export requiring Chromium fails safely without completing publication or crashing API
            var book = await Create(client, "books", new OurChapter.Application.Books.NewBook(
                Guid.NewGuid(),
                new OurChapter.Domain.Design("Missing Chromium Book",
                    [new OurChapter.Domain.Canvas(Guid.NewGuid(), 210, 210,
                        [new OurChapter.Domain.Element(Guid.NewGuid(), "text", 10, 10, 100, 30, 1, Text: "Hello")])])));
            var pdfExport = await Create(client, "exports", new OutputRequest(
                Guid.NewGuid(), "pdf", book.Id, new PrintSettings("A4"), 1));

            using (var scope = isolatedHost.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
                var exportJob = await db.Jobs.SingleAsync(j => j.Kind == "export" && j.Target == pdfExport.Id, Ct);
                await Prioritize(db, pdfExport.Id);

                Assert.True(await scope.ServiceProvider.GetRequiredService<JobPump>().Once(Ct));
                db.ChangeTracker.Clear();

                var updatedExportJob = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == exportJob.Id, Ct);
                Assert.False(updatedExportJob.Done);
                Assert.Equal("job.failed", updatedExportJob.Failure);
                Assert.False(File.Exists(Path.Combine(app.Root, $"{pdfExport.Id:N}.pdf")));
            }

            // 4. Unrelated API operations and health checks continue working normally
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Api + "account", Ct)).StatusCode);
        }
        finally
        {
            contentRoot.Delete(true);
        }
    }

    [Fact]
    public void MonsterAspWebConfigIsIisCompatibleAndProtectsApiRoutes()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "OurChapter.sln"))) dir = dir.Parent!;
        var webConfigPath = Path.Combine(dir.FullName, "deploy", "monsterasp", "web.config");
        var doc = System.Xml.Linq.XDocument.Load(webConfigPath);

        Assert.Empty(doc.Descendants("webSockets"));
        var hidden = doc.Descendants("hiddenSegments").Single();
        Assert.DoesNotContain(hidden.Elements("add"),
            e => string.Equals((string?)e.Attribute("segment"), "backups", StringComparison.OrdinalIgnoreCase));
        var appDataOps = hidden.Elements()
            .Where(e => string.Equals((string?)e.Attribute("segment"), "App_Data", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Name.LocalName).ToArray();
        Assert.Equal(new[] { "remove", "add" }, appDataOps);
        var aspNet = doc.Descendants("aspNetCore").Single();
        Assert.Equal("inprocess", (string?)aspNet.Attribute("hostingModel"));
        var limit = doc.Descendants("requestLimits").Single();
        Assert.Equal("536870912", (string?)limit.Attribute("maxAllowedContentLength"));

        var iisOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Builder.IISServerOptions>>().Value;
        Assert.Equal(536_870_912, iisOptions.MaxRequestBodySize);
    }

    [Fact]
    public async Task ExternalConfigFileLoadsAtRuntimeWithEnvOverridePrecedence()
    {
        var scratch = Directory.CreateTempSubdirectory("oc-ext-cfg-");
        var cfgPath = Path.Combine(scratch.FullName, "appsettings.External.json");
        var prevFile = Environment.GetEnvironmentVariable("OURCHAPTER_CONFIG_FILE");
        var prevOverride = Environment.GetEnvironmentVariable("Worker__HousekeepingIntervalMinutes");
        try
        {
            await File.WriteAllTextAsync(cfgPath, """{"Worker":{"HousekeepingIntervalMinutes":42,"FfmpegTimeoutSeconds":180}}""", Ct);
            Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", cfgPath);
            Environment.SetEnvironmentVariable("Worker__HousekeepingIntervalMinutes", "27");

            await using var host = app.WithWebHostBuilder(_ => { });
            var opts = host.Services.GetRequiredService<WorkerOptions>();
            Assert.Equal(180, opts.FfmpegTimeoutSeconds);
            Assert.Equal(27, opts.HousekeepingIntervalMinutes);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OURCHAPTER_CONFIG_FILE", prevFile);
            Environment.SetEnvironmentVariable("Worker__HousekeepingIntervalMinutes", prevOverride);
            scratch.Delete(true);
        }
    }
}
