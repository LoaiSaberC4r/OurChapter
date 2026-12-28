using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Hosting;
using OurChapter.Infrastructure.Email;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure;

// Run before either process starts serving or consuming private work. Validates
// private storage isolation, certificates, SMTP outbox settings, tool paths,
// and PublicOrigin according to Hosting:RequireHttps without blocking initial
// database creation or imposing database/volume encryption gates.
internal sealed class DeploymentSecurity(
    IHostEnvironment environment,
    IConfiguration config,
    MediaToolOptions tools) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        if (tools.ValidateOnStartup)
        {
            ValidateToolPath(tools.FfmpegPath, "Tools:FfmpegPath");
            ValidateToolPath(tools.FfprobePath, "Tools:FfprobePath");
            ValidateToolPath(tools.ResolveChromium(config), "Tools:ChromiumPath");
        }

        string Required(string name) => !string.IsNullOrWhiteSpace(config[name]) ? config[name]! :
            throw new InvalidOperationException("Configuration required for " + name);
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        var requireHttps = PublicOriginPolicy.RequireHttps(config);
        var publicOriginMessage = requireHttps
            ? "Use an HTTPS public origin without credentials."
            : "Use an HTTP or HTTPS public origin without credentials.";

        if (!string.IsNullOrWhiteSpace(config["PublicOrigin"]))
            Check(PublicOriginPolicy.TryValidate(config["PublicOrigin"], requireHttps, out _), publicOriginMessage);

        if (config.GetValue("EmailOutbox:Enabled", false))
        {
            var smtpHost = Required("Smtp:Host");
            Required("Smtp:From");
            if (!string.IsNullOrEmpty(config["Smtp:User"])) Required("Smtp:Password");
            Check(int.TryParse(config["Smtp:Port"] ?? "587", out var port) && port is > 0 and <= 65535, "Invalid Smtp:Port.");
            _ = SmtpDelivery.ResolveSecurity(config["Smtp:Security"], smtpHost, environment);
        }

        if (environment.IsDevelopment())
        {
            var storage = Required("Storage:Root");
            var keys = Required("Keys:Path");
            Check(Path.IsPathFullyQualified(storage) && Path.IsPathFullyQualified(keys), "Use absolute Storage:Root and Keys:Path.");
            var web = NormalizeDir(Path.Combine(environment.ContentRootPath, "wwwroot"));
            Check(!NormalizeDir(storage).StartsWith(web, StringComparison.OrdinalIgnoreCase) &&
                !NormalizeDir(keys).StartsWith(web, StringComparison.OrdinalIgnoreCase), "Keep storage and keys outside wwwroot.");
        }
        if (!environment.IsProduction()) return Task.CompletedTask;

        var storageRoot = Required("Storage:Root");
        var keysPath = Required("Keys:Path");
        var paths = new List<string> { storageRoot, keysPath };

        var appCertIdentity = ValidateCertificate(config, "Keys", require: true)!;
        if (config["Keys:CertificatePath"] is { Length: > 0 } keyCertPath)
            Check(Path.IsPathFullyQualified(keyCertPath), "Use an absolute private path for Keys:CertificatePath.");

        var providerManagedBackup = string.Equals(config["Backup:Mode"], "ProviderManaged", StringComparison.OrdinalIgnoreCase);
        if (!providerManagedBackup && (config["Backup:Root"] != null || config.GetValue("Backup:EveryHours", 0) != 0))
        {
            paths.AddRange([Required("Backup:Root"), Required("Backup:Keys"), Required("Backup:Exchange")]);
            var backupCertIdentity = ValidateCertificate(config, "Backup", require: true)!;
            Check(!string.Equals(appCertIdentity, backupCertIdentity, StringComparison.OrdinalIgnoreCase),
                "Use a separate certificate for backup keys.");
        }

        Check(paths.All(Path.IsPathFullyQualified), "Use absolute private paths.");
        var roots = paths.Select(NormalizeDir).ToArray();
        Check(roots.All(p => roots.Count(q => p.StartsWith(q, StringComparison.OrdinalIgnoreCase)) == 1),
            "Keep private storage, application keys, backup sets, exchange and backup keys separate.");

        var webRoot = NormalizeDir(Path.Combine(environment.ContentRootPath, "wwwroot"));
        Check(roots.All(p => !p.StartsWith(webRoot, StringComparison.OrdinalIgnoreCase)),
            "Private storage, keys and backups must never reside inside wwwroot.");
        if (config["Keys:CertificatePath"] is { Length: > 0 } certFile)
            Check(!Path.GetFullPath(certFile).StartsWith(webRoot, StringComparison.OrdinalIgnoreCase),
                "Certificate files must never reside inside wwwroot.");

        Check(PublicOriginPolicy.TryValidate(Required("PublicOrigin"), requireHttps, out _), publicOriginMessage);

        ValidateToolPath(tools.FfmpegPath, "Tools:FfmpegPath");
        ValidateToolPath(tools.FfprobePath, "Tools:FfprobePath");
        ValidateToolPath(tools.ResolveChromium(config), "Tools:ChromiumPath");

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private static string NormalizeDir(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;

    private static void ValidateToolPath(string? configuredPath, string key)
    {
        if (string.IsNullOrWhiteSpace(configuredPath)) return;
        var trimmed = configuredPath.Trim();
        if (trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar) || Path.IsPathRooted(trimmed))
        {
            if (!File.Exists(trimmed))
                throw new InvalidOperationException($"Configured tool executable does not exist for {key}.");
        }
    }

    private static string? ValidateCertificate(IConfiguration config, string section, bool require)
    {
        var certPath = config[$"{section}:CertificatePath"];
        var thumbprint = config[$"{section}:CertificateThumbprint"];
        if (!string.IsNullOrWhiteSpace(certPath))
        {
            if (!Path.IsPathFullyQualified(certPath) || !File.Exists(certPath))
                throw new InvalidOperationException($"Production configuration requires an existing absolute file for {section}:CertificatePath.");
            var password = config[$"{section}:CertificatePassword"];
            if (string.IsNullOrEmpty(password))
                throw new InvalidOperationException($"Production configuration required for {section}:CertificatePassword.");
            using var cert = X509CertificateLoader.LoadPkcs12FromFile(certPath, password, X509KeyStorageFlags.EphemeralKeySet);
            return cert.Thumbprint;
        }
        if (!string.IsNullOrWhiteSpace(thumbprint))
            return thumbprint.Trim();
        if (require)
            throw new InvalidOperationException($"Production configuration required for {section}:CertificateThumbprint or {section}:CertificatePath.");
        return null;
    }
}
