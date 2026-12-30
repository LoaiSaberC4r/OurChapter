using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace OurChapter.Infrastructure.Options;

public static class PortablePathResolver
{
    public static string? Resolve(
        string? configuredPath,
        string contentRootPath,
        string configurationKey,
        bool allowBareExecutableName = false)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
            return null;

        if (string.IsNullOrWhiteSpace(contentRootPath))
            throw new InvalidOperationException("Application content root path is required to resolve deployment paths.");

        var trimmed = configuredPath.Trim();
        if (trimmed.Contains('\0'))
            throw new InvalidOperationException($"Invalid path configured for {configurationKey}.");

        if (Path.IsPathFullyQualified(trimmed))
            return Path.GetFullPath(trimmed);

        var isBareName = !Path.IsPathRooted(trimmed)
            && !trimmed.Contains(Path.DirectorySeparatorChar)
            && !trimmed.Contains(Path.AltDirectorySeparatorChar)
            && !trimmed.Contains(':')
            && trimmed is not ("." or "..");

        if (allowBareExecutableName && isBareName)
            return trimmed;

        if (Path.IsPathRooted(trimmed))
        {
            throw new InvalidOperationException(
                $"Configured path for {configurationKey} must be a fully qualified absolute path or a relative path within the application content root.");
        }

        var normalizedRoot = NormalizeRoot(contentRootPath);
        string combined;
        try
        {
            combined = Path.GetFullPath(Path.Combine(normalizedRoot, trimmed));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidOperationException($"Invalid relative path configured for {configurationKey}.", ex);
        }

        if (!IsPathWithin(combined, normalizedRoot, allowEqual: false))
        {
            throw new InvalidOperationException(
                $"Relative path for {configurationKey} must remain within the application content root.");
        }

        return combined;
    }

    public static bool IsPathWithin(string candidatePath, string directoryPath, bool allowEqual = false)
    {
        var fullCandidate = NormalizeRoot(candidatePath);
        var fullDirectory = NormalizeRoot(directoryPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        if (string.Equals(fullCandidate, fullDirectory, comparison))
            return allowEqual;

        var directoryWithSeparator = fullDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? fullDirectory
            : fullDirectory + Path.DirectorySeparatorChar;

        return fullCandidate.StartsWith(directoryWithSeparator, comparison);
    }

    public static bool IsFilesystemPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        return Path.IsPathRooted(trimmed)
            || trimmed.Contains(Path.DirectorySeparatorChar)
            || trimmed.Contains(Path.AltDirectorySeparatorChar);
    }

    private static string NormalizeRoot(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}

public sealed record AdditionalCertificateEntry(string Path, string? Password);

public sealed class DeploymentPaths
{
    public DeploymentPaths(IConfiguration config, IHostEnvironment environment)
        : this(config, environment.ContentRootPath)
    {
    }

    private DeploymentPaths(IConfiguration config, string contentRootPath)
    {
        if (string.IsNullOrWhiteSpace(contentRootPath))
            throw new InvalidOperationException("Application content root path is required.");

        ContentRootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(contentRootPath));
        WebRootPath = Path.Combine(ContentRootPath, "wwwroot");

        StorageRoot = PortablePathResolver.Resolve(config["Storage:Root"], ContentRootPath, "Storage:Root");
        KeysPath = PortablePathResolver.Resolve(config["Keys:Path"], ContentRootPath, "Keys:Path");
        KeysCertificatePath = PortablePathResolver.Resolve(config["Keys:CertificatePath"], ContentRootPath, "Keys:CertificatePath");

        var additional = new List<AdditionalCertificateEntry>();
        var index = 0;
        foreach (var entry in config.GetSection("Keys:AdditionalCertificates").GetChildren())
        {
            var resolved = PortablePathResolver.Resolve(
                entry["Path"],
                ContentRootPath,
                $"Keys:AdditionalCertificates:{index}:Path");
            if (!string.IsNullOrWhiteSpace(resolved))
                additional.Add(new AdditionalCertificateEntry(resolved, entry["Password"]));
            index++;
        }
        AdditionalCertificates = additional;

        FfmpegPath = PortablePathResolver.Resolve(
            config["Tools:FfmpegPath"],
            ContentRootPath,
            "Tools:FfmpegPath",
            allowBareExecutableName: true) ?? "ffmpeg";

        FfprobePath = PortablePathResolver.Resolve(
            config["Tools:FfprobePath"],
            ContentRootPath,
            "Tools:FfprobePath",
            allowBareExecutableName: true) ?? "ffprobe";

        var configuredChromium = config["Tools:ChromiumPath"];
        if (!string.IsNullOrWhiteSpace(configuredChromium))
        {
            ChromiumPath = PortablePathResolver.Resolve(
                configuredChromium,
                ContentRootPath,
                "Tools:ChromiumPath",
                allowBareExecutableName: true);
        }
        else
        {
            ChromiumPath = PortablePathResolver.Resolve(
                config["Rendering:Browser"],
                ContentRootPath,
                "Rendering:Browser",
                allowBareExecutableName: true);
        }

        ToolsWorkingDirectory = PortablePathResolver.Resolve(
            config["Tools:WorkingDirectory"],
            ContentRootPath,
            "Tools:WorkingDirectory");

        ValidateToolsOnStartup = config.GetValue("Tools:ValidateOnStartup", false);
    }

    public static DeploymentPaths Create(IConfiguration config, string contentRootPath) =>
        new(config, contentRootPath);

    public string ContentRootPath { get; }
    public string WebRootPath { get; }
    public string? StorageRoot { get; }
    public string? KeysPath { get; }
    public string? KeysCertificatePath { get; }
    public IReadOnlyList<AdditionalCertificateEntry> AdditionalCertificates { get; }
    public string FfmpegPath { get; }
    public string FfprobePath { get; }
    public string? ChromiumPath { get; }
    public string? ToolsWorkingDirectory { get; }
    public bool ValidateToolsOnStartup { get; }
}

public static class DeploymentDirectoryInitializer
{
    public static void Initialize(DeploymentPaths paths, ILogger? logger = null)
    {
        EnsureRequiredDirectory(paths.StorageRoot, "Storage:Root");
        EnsureRequiredDirectory(paths.KeysPath, "Keys:Path");

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);

        void EnsureOptionalParent(string? filePath, string key)
        {
            if (!PortablePathResolver.IsFilesystemPath(filePath))
                return;

            var parent = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(parent) && seen.Add(parent))
                EnsureOptionalDirectory(parent, key, logger);
        }

        EnsureOptionalParent(paths.KeysCertificatePath, "Keys:CertificatePath");

        if (!string.IsNullOrWhiteSpace(paths.ToolsWorkingDirectory) && seen.Add(paths.ToolsWorkingDirectory))
            EnsureOptionalDirectory(paths.ToolsWorkingDirectory, "Tools:WorkingDirectory", logger);

        EnsureOptionalParent(paths.FfmpegPath, "Tools:FfmpegPath");
        EnsureOptionalParent(paths.FfprobePath, "Tools:FfprobePath");
        EnsureOptionalParent(paths.ChromiumPath, "Tools:ChromiumPath");
    }

    private static void EnsureRequiredDirectory(string? directoryPath, string key)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
            return;

        try
        {
            if (File.Exists(directoryPath))
            {
                throw new InvalidOperationException(
                    $"Configured directory for {key} points to an existing file.");
            }

            if (!Directory.Exists(directoryPath))
                Directory.CreateDirectory(directoryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InvalidOperationException(
                $"Cannot create or access required directory for {key}. Check path configuration and filesystem permissions.",
                ex);
        }
    }

    private static void EnsureOptionalDirectory(string directoryPath, string key, ILogger? logger)
    {
        try
        {
            if (File.Exists(directoryPath))
            {
                logger?.LogWarning(
                    "Optional deployment directory for {ConfigurationKey} cannot be initialized because a file exists at the target path.",
                    key);
                return;
            }

            if (!Directory.Exists(directoryPath))
                Directory.CreateDirectory(directoryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger?.LogWarning(
                "Optional deployment directory for {ConfigurationKey} could not be created or accessed ({ErrorType}). Startup will continue.",
                key,
                ex.GetType().Name);
        }
    }
}
