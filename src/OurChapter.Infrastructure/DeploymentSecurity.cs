using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Email;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure;

// Run before either process starts serving or consuming private work. Validates
// private storage isolation, certificates, SMTP outbox settings, and PublicOrigin
// according to Hosting:RequireHttps without blocking initial database creation,
// imposing database/volume encryption gates, or failing startup on optional external tools.
internal sealed class DeploymentSecurity(
    IHostEnvironment environment,
    IConfiguration config,
    DeploymentPaths paths,
    MediaToolOptions tools,
    ILogger<DeploymentSecurity> logger) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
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

        var webRoot = paths.WebRootPath;

        if (!string.IsNullOrWhiteSpace(paths.ToolsWorkingDirectory))
        {
            Check(!PortablePathResolver.IsPathWithin(paths.ToolsWorkingDirectory, webRoot, allowEqual: true),
                "Keep external tool working directories outside wwwroot.");
        }

        if (!string.IsNullOrWhiteSpace(paths.KeysCertificatePath))
        {
            Check(!PortablePathResolver.IsPathWithin(paths.KeysCertificatePath, webRoot, allowEqual: true),
                "Certificate files must never reside inside wwwroot.");
        }

        foreach (var extra in paths.AdditionalCertificates)
        {
            Check(!PortablePathResolver.IsPathWithin(extra.Path, webRoot, allowEqual: true),
                "Certificate files must never reside inside wwwroot.");
        }

        if (environment.IsDevelopment())
        {
            var storage = paths.StorageRoot ?? throw new InvalidOperationException("Configuration required for Storage:Root");
            var keys = paths.KeysPath ?? throw new InvalidOperationException("Configuration required for Keys:Path");
            Check(Path.IsPathFullyQualified(storage) && Path.IsPathFullyQualified(keys), "Use valid Storage:Root and Keys:Path.");
            Check(!PortablePathResolver.IsPathWithin(storage, webRoot, allowEqual: true) &&
                !PortablePathResolver.IsPathWithin(keys, webRoot, allowEqual: true), "Keep storage and keys outside wwwroot.");
        }

        var isProduction = environment.IsProduction();
        var providerManagedBackup = string.Equals(config["Backup:Mode"], "ProviderManaged", StringComparison.OrdinalIgnoreCase);
        var backupConfigured = !providerManagedBackup && (config["Backup:Root"] != null || config.GetValue("Backup:EveryHours", 0) != 0);

        if (isProduction)
        {
            var storageRoot = paths.StorageRoot ?? throw new InvalidOperationException("Configuration required for Storage:Root");
            var keysPath = paths.KeysPath ?? throw new InvalidOperationException("Configuration required for Keys:Path");
            var privatePaths = new List<string> { storageRoot, keysPath };

            if (backupConfigured)
                privatePaths.AddRange([Required("Backup:Root"), Required("Backup:Keys"), Required("Backup:Exchange")]);

            Check(privatePaths.All(Path.IsPathFullyQualified), "Use absolute private paths.");
            Check(AreDisjoint(privatePaths),
                "Keep private storage, application keys, backup sets, exchange and backup keys separate.");

            Check(privatePaths.All(p => !PortablePathResolver.IsPathWithin(p, webRoot, allowEqual: true)),
                "Private storage, keys and backups must never reside inside wwwroot.");
        }

        // Initialize directories after path security checks pass, never overwriting or deleting existing files.
        DeploymentDirectoryInitializer.Initialize(paths, logger);

        if (!isProduction)
        {
            if (!string.IsNullOrWhiteSpace(paths.KeysCertificatePath))
                ValidateKeyCertificates(require: false);

            if (tools.ValidateOnStartup)
                LogExternalToolDiagnostics();

            return Task.CompletedTask;
        }

        var appCertIdentity = ValidateKeyCertificates(require: true)!;

        if (backupConfigured)
        {
            var backupCertIdentity = ValidateBackupCertificate(config, require: true)!;
            Check(!string.Equals(appCertIdentity, backupCertIdentity, StringComparison.OrdinalIgnoreCase),
                "Use a separate certificate for backup keys.");
        }

        Check(PublicOriginPolicy.TryValidate(Required("PublicOrigin"), requireHttps, out _), publicOriginMessage);

        if (tools.ValidateOnStartup)
            LogExternalToolDiagnostics();

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private static bool AreDisjoint(IReadOnlyList<string> directories)
    {
        for (var i = 0; i < directories.Count; i++)
        {
            for (var j = 0; j < directories.Count; j++)
            {
                if (i == j) continue;
                if (PortablePathResolver.IsPathWithin(directories[i], directories[j], allowEqual: true))
                    return false;
            }
        }
        return true;
    }

    private void LogExternalToolDiagnostics()
    {
        CheckToolAvailability(tools.FfmpegPath, "Tools:FfmpegPath");
        CheckToolAvailability(tools.FfprobePath, "Tools:FfprobePath");
        CheckToolAvailability(tools.ResolveChromium(config), "Tools:ChromiumPath");

        if (!string.IsNullOrWhiteSpace(tools.WorkingDirectory))
        {
            try
            {
                if (!Directory.Exists(tools.WorkingDirectory))
                {
                    logger.LogWarning(
                        "Optional external tool working directory is unavailable for {ConfigurationKey}. Affected media operations may fail until provisioned.",
                        "Tools:WorkingDirectory");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(
                    "Optional external tool working directory check failed for {ConfigurationKey} ({ErrorType}).",
                    "Tools:WorkingDirectory",
                    ex.GetType().Name);
            }
        }
    }

    private void CheckToolAvailability(string? configuredPath, string key)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
            return;

        var trimmed = configuredPath.Trim();
        if (!PortablePathResolver.IsFilesystemPath(trimmed))
            return;

        try
        {
            if (!File.Exists(trimmed))
            {
                logger.LogWarning(
                    "Optional external tool executable was not found for {ConfigurationKey}. Startup will continue, and operations requiring this tool will fail until it is provisioned.",
                    key);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                "Optional external tool executable could not be accessed for {ConfigurationKey} ({ErrorType}). Startup will continue.",
                key,
                ex.GetType().Name);
        }
    }

    private string? ValidateKeyCertificates(bool require)
    {
        var certPath = paths.KeysCertificatePath;
        var thumbprint = config["Keys:CertificateThumbprint"];
        if (!string.IsNullOrWhiteSpace(certPath))
        {
            if (!Path.IsPathFullyQualified(certPath) || !File.Exists(certPath))
                throw new InvalidOperationException("Production configuration requires an existing file for Keys:CertificatePath.");

            var password = config["Keys:CertificatePassword"];
            if (require && string.IsNullOrEmpty(password))
                throw new InvalidOperationException("Production configuration required for Keys:CertificatePassword.");
            if (password is null)
                throw new InvalidOperationException("Set Keys:CertificatePassword when using Keys:CertificatePath.");

            using var cert = X509CertificateLoader.LoadPkcs12FromFile(certPath, password, X509KeyStorageFlags.EphemeralKeySet);

            var index = 0;
            foreach (var extra in paths.AdditionalCertificates)
            {
                if (!Path.IsPathFullyQualified(extra.Path) || !File.Exists(extra.Path))
                {
                    throw new InvalidOperationException(
                        $"Configured additional certificate file does not exist for Keys:AdditionalCertificates:{index}:Path.");
                }
                using var extraCert = X509CertificateLoader.LoadPkcs12FromFile(extra.Path, extra.Password, X509KeyStorageFlags.EphemeralKeySet);
                index++;
            }

            return cert.Thumbprint;
        }
        if (!string.IsNullOrWhiteSpace(thumbprint))
            return thumbprint.Trim();
        if (require)
            throw new InvalidOperationException("Production configuration required for Keys:CertificateThumbprint or Keys:CertificatePath.");
        return null;
    }

    private static string? ValidateBackupCertificate(IConfiguration config, bool require)
    {
        var certPath = config["Backup:CertificatePath"];
        var thumbprint = config["Backup:CertificateThumbprint"];
        if (!string.IsNullOrWhiteSpace(certPath))
        {
            if (!Path.IsPathFullyQualified(certPath) || !File.Exists(certPath))
                throw new InvalidOperationException("Production configuration requires an existing absolute file for Backup:CertificatePath.");
            var password = config["Backup:CertificatePassword"];
            if (string.IsNullOrEmpty(password))
                throw new InvalidOperationException("Production configuration required for Backup:CertificatePassword.");
            using var cert = X509CertificateLoader.LoadPkcs12FromFile(certPath, password, X509KeyStorageFlags.EphemeralKeySet);
            return cert.Thumbprint;
        }
        if (!string.IsNullOrWhiteSpace(thumbprint))
            return thumbprint.Trim();
        if (require)
            throw new InvalidOperationException("Production configuration required for Backup:CertificateThumbprint or Backup:CertificatePath.");
        return null;
    }
}
