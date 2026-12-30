using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Media;
using OurChapter.Infrastructure.Options;

namespace OurChapter.IntegrationTests;

public sealed class PortableDeploymentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("App_Data/OurChapter/Media", "App_Data", "OurChapter", "Media")]
    [InlineData("App_Data/OurChapter/DataProtection", "App_Data", "OurChapter", "DataProtection")]
    [InlineData("App_Data/OurChapter/Certificates/ourchapter.pfx", "App_Data", "OurChapter", "Certificates", "ourchapter.pfx")]
    [InlineData("App_Data/OurChapter/Tools/FFmpeg/ffmpeg.exe", "App_Data", "OurChapter", "Tools", "FFmpeg", "ffmpeg.exe")]
    [InlineData("App_Data/OurChapter/Tools/FFmpeg/ffprobe.exe", "App_Data", "OurChapter", "Tools", "FFmpeg", "ffprobe.exe")]
    [InlineData("App_Data/OurChapter/Tools/Chromium/chrome.exe", "App_Data", "OurChapter", "Tools", "Chromium", "chrome.exe")]
    [InlineData("App_Data/OurChapter/Temp", "App_Data", "OurChapter", "Temp")]
    public void RelativePathsResolveAgainstDifferentContentRoots(string configured, params string[] expectedSegments)
    {
        var rootA = Directory.CreateTempSubdirectory("oc-root-a-");
        var rootB = Directory.CreateTempSubdirectory("oc-root-b-");
        try
        {
            var resolvedA = PortablePathResolver.Resolve(configured, rootA.FullName, "Test:Path", allowBareExecutableName: true);
            var resolvedB = PortablePathResolver.Resolve(configured, rootB.FullName, "Test:Path", allowBareExecutableName: true);

            Assert.Equal(Path.GetFullPath(Path.Combine([rootA.FullName, .. expectedSegments])), resolvedA);
            Assert.Equal(Path.GetFullPath(Path.Combine([rootB.FullName, .. expectedSegments])), resolvedB);
            Assert.NotEqual(resolvedA, resolvedB);
        }
        finally
        {
            rootA.Delete(true);
            rootB.Delete(true);
        }
    }

    [Fact]
    public void ResolverPreservesValidAbsolutesBareToolNamesAndOptionalValues()
    {
        var scratch = Directory.CreateTempSubdirectory("oc-abs-");
        try
        {
            var contentRoot = Directory.CreateDirectory(Path.Combine(scratch.FullName, "site")).FullName;
            var externalDir = Path.Combine(scratch.FullName, "external", "media");

            Assert.Equal(Path.GetFullPath(externalDir), PortablePathResolver.Resolve(externalDir, contentRoot, "Storage:Root"));
            Assert.Equal("ffmpeg", PortablePathResolver.Resolve("ffmpeg", contentRoot, "Tools:FfmpegPath", allowBareExecutableName: true));
            Assert.Equal("ffprobe", PortablePathResolver.Resolve("ffprobe", contentRoot, "Tools:FfprobePath", allowBareExecutableName: true));
            Assert.Null(PortablePathResolver.Resolve("   ", contentRoot, "Tools:WorkingDirectory"));

            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:Root"] = "App_Data/OurChapter/Media",
                ["Keys:Path"] = "App_Data/OurChapter/DataProtection",
                ["Keys:CertificatePath"] = "App_Data/OurChapter/Certificates/ourchapter.pfx",
                ["Tools:FfmpegPath"] = "App_Data/OurChapter/Tools/FFmpeg/ffmpeg.exe",
                ["Tools:FfprobePath"] = "App_Data/OurChapter/Tools/FFmpeg/ffprobe.exe",
                ["Tools:ChromiumPath"] = "App_Data/OurChapter/Tools/Chromium/chrome.exe",
                ["Tools:WorkingDirectory"] = "App_Data/OurChapter/Temp"
            }).Build();

            var paths = DeploymentPaths.Create(config, contentRoot);
            var storage = new PrivateStorage(paths);
            var tools = MediaToolOptions.FromDeploymentPaths(paths);

            Assert.Equal(Path.Combine(contentRoot, "App_Data", "OurChapter", "Media"), storage.Root);
            Assert.Equal(Path.Combine(contentRoot, "App_Data", "OurChapter", "Tools", "FFmpeg", "ffmpeg.exe"), tools.ResolveFfmpeg());
            Assert.Equal(Path.Combine(contentRoot, "App_Data", "OurChapter", "Tools", "FFmpeg", "ffprobe.exe"), tools.ResolveFfprobe());
            Assert.Equal(Path.Combine(contentRoot, "App_Data", "OurChapter", "Tools", "Chromium", "chrome.exe"), tools.ResolveChromium(config));
            Assert.Equal(Path.Combine(contentRoot, "App_Data", "OurChapter", "Temp"), tools.WorkingDirectory);
        }
        finally
        {
            scratch.Delete(true);
        }
    }

    [Theory]
    [InlineData("../../OutsideApplication")]
    [InlineData("App_Data/../../../ExternalDirectory")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("App_Data/..")]
    public void UnsafeRelativePathTraversalIsRejected(string unsafePath)
    {
        var scratch = Directory.CreateTempSubdirectory("oc-traversal-");
        try
        {
            var contentRoot = Directory.CreateDirectory(Path.Combine(scratch.FullName, "Publish")).FullName;
            Assert.Throws<InvalidOperationException>(() =>
                PortablePathResolver.Resolve(unsafePath, contentRoot, "Storage:Root", allowBareExecutableName: true));
        }
        finally
        {
            scratch.Delete(true);
        }
    }

    [Fact]
    public void DirectoryInitializationCreatesMissingDirectoriesPreservesFilesAndIsIdempotent()
    {
        var contentRoot = Directory.CreateTempSubdirectory("oc-init-");
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:Root"] = "App_Data/OurChapter/Media",
                ["Keys:Path"] = "App_Data/OurChapter/DataProtection",
                ["Keys:CertificatePath"] = "App_Data/OurChapter/Certificates/ourchapter.pfx",
                ["Tools:FfmpegPath"] = "App_Data/OurChapter/Tools/FFmpeg/ffmpeg.exe",
                ["Tools:FfprobePath"] = "App_Data/OurChapter/Tools/FFmpeg/ffprobe.exe",
                ["Tools:ChromiumPath"] = "App_Data/OurChapter/Tools/Chromium/chrome.exe",
                ["Tools:WorkingDirectory"] = "App_Data/OurChapter/Temp"
            }).Build();

            var paths = DeploymentPaths.Create(config, contentRoot.FullName);
            DeploymentDirectoryInitializer.Initialize(paths);

            var expectedDirs = new[]
            {
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Certificates"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "DataProtection"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Media"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Temp"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Tools", "FFmpeg"),
                Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Tools", "Chromium")
            };

            var sentinels = new Dictionary<string, string>();
            foreach (var dir in expectedDirs)
            {
                Assert.True(Directory.Exists(dir), $"Expected directory to be created: {dir}");
                var file = Path.Combine(dir, "preserve.txt");
                var content = "keep-" + Path.GetFileName(dir);
                File.WriteAllText(file, content);
                sentinels[file] = content;
            }

            // Repeated initialization must be idempotent and preserve existing files
            DeploymentDirectoryInitializer.Initialize(paths);

            foreach (var (file, expectedContent) in sentinels)
            {
                Assert.True(File.Exists(file));
                Assert.Equal(expectedContent, File.ReadAllText(file));
            }
        }
        finally
        {
            contentRoot.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProductionStartupSucceedsWithRelativeCertAndMissingOptionalTools(bool validateOnStartup)
    {
        var contentRoot = Directory.CreateTempSubdirectory("oc-prod-tools-");
        try
        {
            const string pfxPassword = "TestPfxPassword!2026";
            var certDir = Directory.CreateDirectory(Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "Certificates"));
            var pfxPath = Path.Combine(certDir.FullName, "ourchapter.pfx");
            WriteSelfSignedPfx(pfxPath, pfxPassword);

            var config = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = "Server=offline.invalid;Database=StartupCheck;Integrated Security=True",
                ["Security:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
                ["Storage:Root"] = "App_Data/OurChapter/Media",
                ["Keys:Path"] = "App_Data/OurChapter/DataProtection",
                ["Keys:CertificatePath"] = "App_Data/OurChapter/Certificates/ourchapter.pfx",
                ["Keys:CertificatePassword"] = pfxPassword,
                ["Tools:FfmpegPath"] = "App_Data/OurChapter/Tools/FFmpeg/ffmpeg.exe",
                ["Tools:FfprobePath"] = "App_Data/OurChapter/Tools/FFmpeg/ffprobe.exe",
                ["Tools:ChromiumPath"] = "App_Data/OurChapter/Tools/Chromium/chrome.exe",
                ["Tools:WorkingDirectory"] = "App_Data/OurChapter/Temp",
                ["Tools:ValidateOnStartup"] = validateOnStartup.ToString(),
                ["Worker:Mode"] = "Disabled",
                ["PublicOrigin"] = "http://localhost:8090",
                ["Hosting:RequireHttps"] = "false",
                ["Backup:Mode"] = "ProviderManaged",
                ["EmailOutbox:Enabled"] = "false"
            };

            string protectedSample;
            using (var host = Host.CreateDefaultBuilder()
                .UseEnvironment("Production")
                .UseContentRoot(contentRoot.FullName)
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(config))
                .ConfigureServices((ctx, s) => s.AddBackend(ctx.Configuration, worker: true))
                .Build())
            {
                await host.StartAsync(Ct);
                var protector = host.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("OurChapter.PortableTest");
                protectedSample = protector.Protect("portable-secret-check");
                Assert.Equal("portable-secret-check", protector.Unprotect(protectedSample));
                await host.StopAsync(Ct);
            }

            // Confirm persisted key ring is encrypted and survives restart
            var keysDir = Path.Combine(contentRoot.FullName, "App_Data", "OurChapter", "DataProtection");
            var keyFiles = Directory.GetFiles(keysDir, "key-*.xml");
            Assert.NotEmpty(keyFiles);
            Assert.Contains("encryptedKey", await File.ReadAllTextAsync(keyFiles[0], Ct), StringComparison.OrdinalIgnoreCase);

            using (var restarted = Host.CreateDefaultBuilder()
                .UseEnvironment("Production")
                .UseContentRoot(contentRoot.FullName)
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(config))
                .ConfigureServices((ctx, s) => s.AddBackend(ctx.Configuration, worker: true))
                .Build())
            {
                await restarted.StartAsync(Ct);
                var protector = restarted.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("OurChapter.PortableTest");
                Assert.Equal("portable-secret-check", protector.Unprotect(protectedSample));
                await restarted.StopAsync(Ct);
            }
        }
        finally
        {
            contentRoot.Delete(true);
        }
    }

    [Fact]
    public async Task ProductionCertificateValidationStillRejectsMissingOrUnsafeRelativeCertificates()
    {
        var contentRoot = Directory.CreateTempSubdirectory("oc-prod-cert-fail-");
        try
        {
            var baseConfig = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = "Server=offline.invalid;Database=StartupCheck;Integrated Security=True",
                ["Security:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
                ["Storage:Root"] = "App_Data/OurChapter/Media",
                ["Keys:Path"] = "App_Data/OurChapter/DataProtection",
                ["Keys:CertificatePath"] = "App_Data/OurChapter/Certificates/ourchapter.pfx",
                ["Keys:CertificatePassword"] = "TestPfxPassword!2026",
                ["Worker:Mode"] = "Disabled",
                ["PublicOrigin"] = "http://localhost:8090",
                ["Hosting:RequireHttps"] = "false",
                ["Backup:Mode"] = "ProviderManaged",
                ["EmailOutbox:Enabled"] = "false"
            };

            // Missing Production PFX file is rejected
            using (var host = Host.CreateDefaultBuilder()
                .UseEnvironment("Production")
                .UseContentRoot(contentRoot.FullName)
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(baseConfig))
                .ConfigureServices((ctx, s) => s.AddBackend(ctx.Configuration, worker: true))
                .Build())
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
                Assert.Contains("Keys:CertificatePath", ex.Message, StringComparison.Ordinal);
            }

            // Relative certificate path inside wwwroot is rejected
            var webCert = Path.Combine(Directory.CreateDirectory(Path.Combine(contentRoot.FullName, "wwwroot")).FullName, "ourchapter.pfx");
            WriteSelfSignedPfx(webCert, "TestPfxPassword!2026");
            baseConfig["Keys:CertificatePath"] = "wwwroot/ourchapter.pfx";
            using (var host = Host.CreateDefaultBuilder()
                .UseEnvironment("Production")
                .UseContentRoot(contentRoot.FullName)
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(baseConfig))
                .ConfigureServices((ctx, s) => s.AddBackend(ctx.Configuration, worker: true))
                .Build())
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
                Assert.Contains("wwwroot", ex.Message, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            contentRoot.Delete(true);
        }
    }

    [Theory]
    [InlineData("src/OurChapter.Api/web.config")]
    [InlineData("deploy/monsterasp/web.config")]
    public void IisWebConfigProtectsAppDataAndCertificatesWithoutDuplicateSegments(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "OurChapter.sln"))) dir = dir.Parent!;
        var doc = XDocument.Load(Path.Combine(dir.FullName, relativePath));

        Assert.Empty(doc.Descendants("webSockets"));
        var hidden = doc.Descendants("hiddenSegments").Single();
        var appDataOps = hidden.Elements()
            .Where(e => string.Equals((string?)e.Attribute("segment"), "App_Data", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Name.LocalName).ToArray();
        Assert.Equal(new[] { "remove", "add" }, appDataOps);
        Assert.DoesNotContain(hidden.Elements("add"),
            e => string.Equals((string?)e.Attribute("segment"), "backups", StringComparison.OrdinalIgnoreCase));

        var fileExt = doc.Descendants("fileExtensions").Single();
        var pfxOps = fileExt.Elements()
            .Where(e => string.Equals((string?)e.Attribute("fileExtension"), ".pfx", StringComparison.OrdinalIgnoreCase))
            .Select(e => (e.Name.LocalName, (string?)e.Attribute("allowed"))).ToArray();
        Assert.Equal(new (string, string?)[] { ("remove", null), ("add", "false") }, pfxOps);
    }

    private static void WriteSelfSignedPfx(string path, string password)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=OurChapter-Portable-Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, password));
    }
}
