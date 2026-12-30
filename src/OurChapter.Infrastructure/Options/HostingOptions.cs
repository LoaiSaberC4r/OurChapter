namespace OurChapter.Infrastructure.Options;

public enum WorkerMode
{
    Standalone = 0,
    Embedded = 1,
    Disabled = 2
}

public enum HostingProfile
{
    Standard = 0,
    LowResource = 1
}

public sealed class WorkerOptions
{
    public WorkerMode Mode { get; init; } = WorkerMode.Embedded;
    public HostingProfile Profile { get; init; } = HostingProfile.Standard;
    public int? MinPollIntervalMs { get; init; }
    public int? MaxPollIntervalMs { get; init; }
    public int? HeavyConcurrency { get; init; }
    public int? FfmpegThreads { get; init; }
    public int FfmpegTimeoutSeconds { get; init; } = 300;
    public int FfprobeTimeoutSeconds { get; init; } = 90;
    public int HousekeepingIntervalMinutes { get; init; } = 15;
    public int? EmailIdleMaxPollSeconds { get; init; }

    public int EffectiveMinPollIntervalMs => MinPollIntervalMs ?? (Profile == HostingProfile.LowResource ? 2000 : 1500);
    public int EffectiveMaxPollIntervalMs => MaxPollIntervalMs ?? (Profile == HostingProfile.LowResource ? 15000 : 5000);
    public int EffectiveHeavyConcurrency => HeavyConcurrency ?? (Profile == HostingProfile.LowResource ? 1 : 2);
    public int EffectiveFfmpegThreads => FfmpegThreads ?? (Profile == HostingProfile.LowResource ? 1 : 2);
    public int EffectiveEmailIdleMaxPollSeconds => EmailIdleMaxPollSeconds ?? (Profile == HostingProfile.LowResource ? 30 : 15);

    public void Validate()
    {
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(Profile))
            throw new InvalidOperationException("Invalid Worker configuration.");
        if (EffectiveMinPollIntervalMs is < 100 or > 60_000 ||
            EffectiveMaxPollIntervalMs < EffectiveMinPollIntervalMs || EffectiveMaxPollIntervalMs > 300_000 ||
            EffectiveHeavyConcurrency is < 1 or > 16 ||
            EffectiveFfmpegThreads is < 1 or > 16 ||
            FfmpegTimeoutSeconds is < 15 or > 3600 ||
            FfprobeTimeoutSeconds is < 5 or > 600 ||
            HousekeepingIntervalMinutes is < 1 or > 1440 ||
            EffectiveEmailIdleMaxPollSeconds is < 1 or > 600)
            throw new InvalidOperationException("Invalid Worker resource limits.");
    }
}

public sealed class MediaToolOptions
{
    public string? FfmpegPath { get; init; }
    public string? FfprobePath { get; init; }
    public string? ChromiumPath { get; init; }
    public string? WorkingDirectory { get; init; }
    public bool ValidateOnStartup { get; init; }

    public static MediaToolOptions FromDeploymentPaths(DeploymentPaths paths) => new()
    {
        FfmpegPath = paths.FfmpegPath,
        FfprobePath = paths.FfprobePath,
        ChromiumPath = paths.ChromiumPath,
        WorkingDirectory = paths.ToolsWorkingDirectory,
        ValidateOnStartup = paths.ValidateToolsOnStartup
    };

    public string ResolveFfmpeg() => string.IsNullOrWhiteSpace(FfmpegPath) ? "ffmpeg" : FfmpegPath.Trim();
    public string ResolveFfprobe() => string.IsNullOrWhiteSpace(FfprobePath) ? "ffprobe" : FfprobePath.Trim();
    public string? ResolveChromium(IConfiguration config) =>
        !string.IsNullOrWhiteSpace(ChromiumPath) ? ChromiumPath.Trim() :
        !string.IsNullOrWhiteSpace(config["Rendering:Browser"]) ? config["Rendering:Browser"]!.Trim() : null;
}

public sealed class HeavyWorkCoordinator(WorkerOptions options) : IDisposable
{
    private readonly SemaphoreSlim gate = new(options.EffectiveHeavyConcurrency, options.EffectiveHeavyConcurrency);

    public static bool IsHeavy(string kind) =>
        kind is "media" or "export" or "generation" or "import" or "derivatives" or "backup" or "restore-check";

    public bool Active => gate.CurrentCount < options.EffectiveHeavyConcurrency;

    public bool TryAcquire(string kind) => !IsHeavy(kind) || gate.Wait(0);

    public void Release(string kind)
    {
        if (IsHeavy(kind)) gate.Release();
    }

    public void Dispose() => gate.Dispose();
}

public static class PublicOriginPolicy
{
    public static bool RequireHttps(IConfiguration config) =>
        config.GetValue("Hosting:RequireHttps", false);

    public static bool TryValidate(IConfiguration config, out Uri? uri) =>
        TryValidate(config["PublicOrigin"], RequireHttps(config), out uri);

    public static bool TryValidate(string? value, bool requireHttps, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var trimmed = value.Trim();
        if (trimmed.Contains('@') || !Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
            return false;

        var schemeAllowed = requireHttps
            ? string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            : string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
              || string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

        if (!schemeAllowed ||
            string.IsNullOrWhiteSpace(parsed.Host) ||
            parsed.HostNameType == UriHostNameType.Unknown ||
            !string.IsNullOrEmpty(parsed.UserInfo) ||
            !string.IsNullOrEmpty(parsed.Query) ||
            !string.IsNullOrEmpty(parsed.Fragment) ||
            !string.Equals(parsed.AbsolutePath, "/", StringComparison.Ordinal))
        {
            return false;
        }

        uri = parsed;
        return true;
    }
}
