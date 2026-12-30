using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Options;

namespace OurChapter.Infrastructure.Media;

public sealed class Processor(
    OurChapterDbContext db,
    IPrivateVolume files,
    TimeProvider time,
    StorageLimits limits,
    MediaToolOptions tools,
    WorkerOptions workerOptions,
    ILogger<Processor> logger) : StagedJob(files)
{
    private sealed record Metadata(int Width, int Height, string Digest, double? Seconds, DateTimeOffset? Captured);
    private MediaDetails? details;
    private long? imageHash;
    private Metadata? result;
    public override string Kind => "media";
    private IQueryable<Asset> Current(Job job) => db.Assets.IgnoreQueryFilters(["ActorVisibility"]).Where(x =>
        x.Id == job.Target && x.UserId == job.UserId && x.SpaceId == job.SpaceId && x.State == "processing" && x.Deleted == null);

    public override async Task Run(Job job, CancellationToken ct)
    {
        result = null;
        imageHash = null;
        details = new(time.GetUtcNow());
        var asset = await Current(job).AsNoTracking().SingleOrDefaultAsync(ct);
        if (asset == null) return;
        await Authorize(job, ct);
        var temp = Stage("original");
        await using (var dest = Files.Create(temp, "tmp"))
        {
            await foreach (var chunk in db.Chunks.Where(x => x.AssetId == asset.Id).OrderBy(x => x.Offset).AsAsyncEnumerable().WithCancellation(ct))
            {
                await using var part = Files.Read(chunk.Key, "part");
                Require(chunk.Offset == dest.Length && part.Length == chunk.Size);
                Require(Convert.ToHexString(await SHA256.HashDataAsync(part, ct)) == chunk.Hash, "chunk.incomplete");
                part.Position = 0;
                await part.CopyToAsync(dest, ct);
            }
            Require(dest.Length == asset.Size);
        }
        string digest;
        var header = new byte[Math.Min(64, asset.Size)];
        await using (var input = Files.Read(temp, "tmp"))
        {
            await input.ReadExactlyAsync(header, ct);
            Require(Signature(header, asset.Mime), "media.signature");
            input.Position = 0;
            if (asset.Kind == "attachment") Attachment.Check(input, asset.Mime);
            input.Position = 0;
            digest = Convert.ToHexString(await SHA256.HashDataAsync(input, ct));
        }
        double? seconds = null;
        DateTimeOffset? captured = null;
        var path = Files.FilePath(temp, "tmp");
        var width = 0;
        var height = 0;
        if (asset.Kind != "attachment")
        {
            var threads = workerOptions.EffectiveFfmpegThreads.ToString(CultureInfo.InvariantCulture);
            var ffmpeg = tools.ResolveFfmpeg();
            var ffprobe = tools.ResolveFfprobe();
            var workingDir = ResolveWorkingDirectory(tools, Files.Root, logger);
            var probeTimeout = TimeSpan.FromSeconds(workerOptions.FfprobeTimeoutSeconds);
            var ffmpegTimeout = TimeSpan.FromSeconds(workerOptions.FfmpegTimeoutSeconds);

            var format = asset.Mime switch
            {
                "image/png" => "png_pipe",
                "image/jpeg" => "jpeg_pipe",
                "image/webp" => "webp_pipe",
                "video/webm" => "matroska",
                "audio/wav" => "wav",
                "audio/ogg" => "ogg",
                "audio/mpeg" => "mp3",
                "audio/aac" => "aac",
                _ => "mov"
            };
            string[] source = ["-v", "error", "-max_alloc", "134217728", "-protocol_whitelist", "file", "-f", format, "-i", path];
            using var metadata = JsonDocument.Parse(await Execute(ffprobe, [.. source, "-show_entries", "stream=codec_type,width,height,codec_name,sample_rate,channels,avg_frame_rate:format=duration,bit_rate:format_tags=creation_time", "-of", "json"], ct, probeTimeout, workingDir, "ffprobe", logger));
            var audio = asset.Kind == "audio";
            var stream = metadata.RootElement.GetProperty("streams").EnumerateArray().First(x => x.GetProperty("codec_type").GetString() == (audio ? "audio" : "video"));
            var properties = metadata.RootElement.GetProperty("format");
            if (properties.TryGetProperty("duration", out var duration) && double.TryParse(duration.GetString(), CultureInfo.InvariantCulture, out var length)
                && double.IsFinite(length) && length > 0) seconds = length;
            Require(!asset.Voice || seconds is > 0 && seconds <= limits.VoiceSeconds, "media.duration");
            if (properties.TryGetProperty("tags", out var tags) && tags.TryGetProperty("creation_time", out var stamp) &&
                DateTimeOffset.TryParse(stamp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                captured = date.ToUniversalTime();
            if (audio) Require(!metadata.RootElement.GetProperty("streams").EnumerateArray().Any(x => x.GetProperty("codec_type").GetString() == "video"));
            if (asset.Mime == "image/heic") Require(stream.GetProperty("codec_name").GetString() == "hevc");
            if (asset.Mime == "video/webm") Require(stream.GetProperty("codec_name").GetString() is "vp8" or "vp9" or "av1");
            if (!audio)
            {
                width = stream.GetProperty("width").GetInt32();
                height = stream.GetProperty("height").GetInt32();
                Require(width > 0 && height > 0 && (long)width * height <= 60_000_000, "media.pixels");
            }
            details = Inspection.Metadata(metadata.RootElement, path, asset.Kind, time.GetUtcNow());
            var variant = audio ? "sample" : "thumb";
            string[] output = audio ? ["-vn", "-t", "30", "-f", "mp3"] : ["-frames:v", "1", "-vf", Inspection.Scale(limits.Thumbnail), "-c:v", "mjpeg", "-f", "image2"];
            await Execute(ffmpeg, ["-nostdin", "-threads", threads, .. source, "-map_metadata", "-1", .. output, Files.FilePath(Stage(variant), "tmp")], ct, ffmpegTimeout, workingDir, "ffmpeg", logger);
            if (!audio)
            {
                if (asset.Kind == "photo") imageHash = await Inspection.Hash(source, Files, tools, workerOptions, ct, logger);
                foreach (var (name, size) in new[] { ("small", limits.Small), ("preview", limits.Preview) })
                {
                    if (Math.Max(width, height) <= (name == "small" ? limits.Small : limits.Thumbnail)) continue;
                    await Execute(ffmpeg, ["-nostdin", "-threads", threads, .. source, "-map_metadata", "-1", "-frames:v", "1",
                        "-vf", Inspection.Scale(size), "-c:v", "mjpeg", "-f", "image2", Files.FilePath(Stage(name), "tmp")], ct, ffmpegTimeout, workingDir, "ffmpeg", logger);
                }
            }
            if (asset.Mime == "image/heic")
            {
                await Execute(ffmpeg, ["-nostdin", "-threads", threads, .. source, "-map_metadata", "-1", "-frames:v", "1", "-q:v", "2", "-c:v", "mjpeg",
                    "-f", "image2", Files.FilePath(Stage("print"), "tmp")], ct, ffmpegTimeout, workingDir, "ffmpeg", logger);
            }
            if (asset.Kind is "audio" or "video")
            {
                // Produce fragmented MP4 with global_sidx so authenticated browsers can stream
                // and seek via MediaSource bounded Range requests without buffering the entire file.
                string[] play = audio ? ["-vn", "-c:a", "libmp3lame", "-f", "mp3"] :
                    ["-map", "0:v:0", "-map", "0:a:0?", "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2", "-c:v", "libx264", "-threads", threads,
                     "-preset", "veryfast", "-pix_fmt", "yuv420p", "-g", "48", "-c:a", "aac",
                     "-movflags", "+frag_keyframe+empty_moov+default_base_moof+dash+global_sidx", "-f", "mp4"];
                await Execute(ffmpeg, ["-nostdin", "-threads", threads, .. source, "-map_metadata", "-1", .. play, Files.FilePath(Stage("play"), "tmp")], ct, ffmpegTimeout, workingDir, "ffmpeg", logger);
            }
        }
        result = new(width, height, digest, seconds, captured);
    }

    public override async Task<bool> Complete(Job job, CancellationToken ct)
    {
        if (result == null) return false;
        await Authorize(job, ct);
        var asset = await Current(job).SingleOrDefaultAsync(ct);
        if (asset == null) return false;
        Guid? existing = null;
        if (asset.SpaceId is Guid tenant && asset.Scope == "shared")
        {
            existing = await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).Where(x => x.SpaceId == tenant && x.Scope == "shared" &&
                x.State == "ready" && x.Deleted == null && x.Digest == result.Digest && x.Voice == asset.Voice && x.Mime == asset.Mime)
                .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        }
        if (existing.HasValue) asset.Reuse(existing.Value);
        else
        {
            asset.Describe(details!, imageHash);
            asset.Process(result.Width, result.Height, result.Digest, result.Seconds, result.Captured);
        }
        db.Jobs.Add(new Job
        {
            Kind = "parts",
            Target = asset.Id,
            UserId = asset.UserId,
            SpaceId = asset.SpaceId,
            Due = time.GetUtcNow().AddHours(existing.HasValue ? 0 : 1)
        });
        return !existing.HasValue;
    }

    private async Task Authorize(Job job, CancellationToken ct)
    {
        Require(job.SessionId == null || await db.Sessions.AnyAsync(s => s.Id == job.SessionId && s.UserId == job.UserId &&
            !s.Revoked && s.Until > time.GetUtcNow(), ct), "auth.denied", 403);
        Require(await db.Users.AnyAsync(x => x.Id == job.UserId && !x.ErasureRequested && !x.Suspended, ct), "auth.denied", 403);
        Require(job.SpaceId == null || await db.Members.AnyAsync(x => x.UserId == job.UserId && x.SpaceId == job.SpaceId &&
            db.Spaces.Any(s => s.Id == x.SpaceId && !s.Restricted), ct), "auth.denied", 403);
    }

    public static bool Signature(ReadOnlySpan<byte> b, string mime) => mime == "text/plain" ? !b.IsEmpty && !b.Contains((byte)0) : b.Length >= 16 && mime switch
    {
        "image/jpeg" => b[0] == 255 && b[1] == 216 && b[2] == 255,
        "image/png" => b[0] == 137 && b[1..].StartsWith("PNG\r\n\u001a\n"u8),
        "image/webp" => b.StartsWith("RIFF"u8) && b[8..].StartsWith("WEBP"u8),
        "image/heic" => b[4..].StartsWith("ftypheic"u8) || b[4..].StartsWith("ftypmif1"u8),
        "video/mp4" => b[4..].StartsWith("ftyp"u8) && (b[8..].StartsWith("iso"u8) || b[8..].StartsWith("mp4"u8) || b[8..].StartsWith("avc1"u8)),
        "video/quicktime" => b[4..].StartsWith("ftypqt  "u8),
        "audio/mp4" => b[4..].StartsWith("ftyp"u8) && (b[8..].StartsWith("M4A "u8) || b[8..].StartsWith("iso"u8) || b[8..].StartsWith("mp4"u8)),
        "audio/aac" => b[0] == 255 && (b[1] & 246) == 240,
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => b.StartsWith("PK\x03\x04"u8),
        "video/webm" => b.IndexOf("webm"u8) >= 0 && b[0] == 26 && b[1] == 69 && b[2] == 223 && b[3] == 163,
        "audio/mpeg" => b.StartsWith("ID3"u8) || b[0] == 255 && (b[1] & 224) == 224,
        "audio/wav" => b.StartsWith("RIFF"u8) && b[8..].StartsWith("WAVE"u8),
        "audio/ogg" => b.StartsWith("OggS"u8),
        "application/pdf" => b.StartsWith("%PDF-"u8),
        _ => false
    };

    internal static string ResolveWorkingDirectory(MediaToolOptions tools, string storageRoot, ILogger? logger = null)
    {
        var dir = !string.IsNullOrWhiteSpace(tools.WorkingDirectory)
            ? Path.GetFullPath(tools.WorkingDirectory)
            : Path.GetFullPath(storageRoot);
        try
        {
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            return dir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger?.LogWarning(
                "External tool working directory is unavailable ({ErrorType}).",
                ex.GetType().Name);
            throw new InvalidOperationException("External tool working directory is unavailable.", ex);
        }
    }

    internal static async Task<string> Execute(
        string executable,
        string[] args,
        CancellationToken ct,
        TimeSpan? timeout = null,
        string? workingDirectory = null,
        string? toolName = null,
        ILogger? logger = null)
    {
        var effectiveTool = string.IsNullOrWhiteSpace(toolName)
            ? Path.GetFileNameWithoutExtension(executable)
            : toolName;

        if (PortablePathResolver.IsFilesystemPath(executable) && !File.Exists(executable))
        {
            logger?.LogWarning(
                "External tool {Tool} is unavailable because the configured executable was not found.",
                effectiveTool);
            throw new InvalidOperationException(
                $"External tool '{effectiveTool}' is unavailable because the configured executable was not found.");
        }

        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(300);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(effectiveTimeout);
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(workingDirectory)) info.WorkingDirectory = workingDirectory;
        foreach (var arg in args) info.ArgumentList.Add(arg);

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start external tool '{effectiveTool}'.");
        }
        catch (Win32Exception ex)
        {
            logger?.LogWarning(
                "External tool {Tool} could not be launched (Win32Error={NativeErrorCode}).",
                effectiveTool,
                ex.NativeErrorCode);
            throw new InvalidOperationException($"External tool '{effectiveTool}' could not be launched.", ex);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            logger?.LogWarning(
                "External tool {Tool} could not be launched ({ErrorType}).",
                effectiveTool,
                ex.GetType().Name);
            throw new InvalidOperationException($"External tool '{effectiveTool}' could not be launched.", ex);
        }

        using (process)
        {
            using var registration = limit.Token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch { }
            });
            try
            {
                var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
                var text = await process.StandardOutput.ReadToEndAsync(limit.Token);
                await process.WaitForExitAsync(limit.Token);
                await errors;
                if (process.ExitCode != 0)
                {
                    logger?.LogWarning(
                        "External tool {Tool} exited with code {ExitCode}.",
                        effectiveTool,
                        process.ExitCode);
                }
                Require(process.ExitCode == 0, "media.codec");
                return text;
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                logger?.LogWarning(
                    "External tool {Tool} timed out after {TimeoutSeconds}s.",
                    effectiveTool,
                    effectiveTimeout.TotalSeconds);
                throw;
            }
            finally
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch { }
            }
        }
    }
}
