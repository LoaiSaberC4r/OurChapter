using System.Globalization;
using System.Text.Json;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Options;
namespace OurChapter.Infrastructure.Media;

internal static class Inspection
{
    public static string Scale(int size)
    {
        Require(size is >= 64 and <= 4096);
        return $"scale='min({size},iw)':'min({size},ih)':force_original_aspect_ratio=decrease";
    }

    public static async Task<long> Hash(string[] source, IPrivateVolume files, MediaToolOptions tools, WorkerOptions workerOptions, CancellationToken ct, ILogger? logger = null)
    {
        var key = Guid.NewGuid();
        try
        {
            var threads = workerOptions.EffectiveFfmpegThreads.ToString(CultureInfo.InvariantCulture);
            var workingDir = Processor.ResolveWorkingDirectory(tools, files.Root, logger);
            await Processor.Execute(tools.ResolveFfmpeg(), ["-nostdin", "-threads", threads, .. source, "-frames:v", "1",
                "-vf", "scale=9:8:flags=area,format=gray", "-f", "rawvideo", files.FilePath(key, "tmp")],
                ct, TimeSpan.FromSeconds(workerOptions.FfmpegTimeoutSeconds), workingDir, "ffmpeg", logger);
            var pixels = await File.ReadAllBytesAsync(files.FilePath(key, "tmp"), ct);
            Require(pixels.Length == 72, "media.codec");
            long hash = 0;
            for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++)
                    if (pixels[y * 9 + x] > pixels[y * 9 + x + 1]) hash |= 1L << (y * 8 + x);
            return hash;
        }
        finally { files.Remove(key, "tmp"); }
    }

    public static MediaDetails Metadata(JsonElement probe, string path, string kind, DateTimeOffset now)
    {
        string? Value(JsonElement node, string name) => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var v) ? v.ToString() : null;
        int? Positive(JsonElement node, string name) => int.TryParse(Value(node, name), out var n) && n > 0 ? n : null;
        var streams = probe.GetProperty("streams").EnumerateArray();
        var audio = streams.FirstOrDefault(x => Value(x, "codec_type") == "audio");
        var video = streams.FirstOrDefault(x => Value(x, "codec_type") == "video");
        double? rate = null;
        if (Value(video, "avg_frame_rate")?.Split('/') is [var a, var b] && int.TryParse(a, out var n) &&
            int.TryParse(b, out var d) && d > 0 && n > 0 && (double)n / d <= 1000) rate = (double)n / d;
        var info = new MediaDetails(now, VideoCodec: Value(video, "codec_name"), AudioCodec: Value(audio, "codec_name"),
            SampleRate: Positive(audio, "sample_rate"), Channels: Positive(audio, "channels"),
            BitRate: Positive(probe.GetProperty("format"), "bit_rate"), FrameRate: rate);
        if (kind != "photo") return info;
        try
        {
            using var stream = File.OpenRead(path);
            var metadata = ImageMetadataReader.ReadMetadata(stream);
            var exif = metadata.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            var offset = exif?.GetString(0x9011);
            if (exif != null && exif.TryGetDateTime(0x9003, out var date) && date.Year >= 1800 && date <= now.DateTime.AddDays(2))
                info = info with
                {
                    LocalCapture = DateTime.SpecifyKind(date, DateTimeKind.Unspecified),
                    Offset = offset is { Length: 6 } && offset[0] is '+' or '-' &&
                        TimeSpan.TryParseExact(offset[1..], @"hh\:mm", CultureInfo.InvariantCulture, out var zone) && zone.TotalHours <= 14 ? offset : null
                };
            if (metadata.OfType<ExifIfd0Directory>().FirstOrDefault()?.TryGetInt32(0x112, out var orientation) == true && orientation is >= 1 and <= 8)
                info = info with { Orientation = orientation };
            if (metadata.OfType<GpsDirectory>().FirstOrDefault()?.TryGetGeoLocation(out var point) == true &&
                point.Latitude is >= -90 and <= 90 && point.Longitude is >= -180 and <= 180)
                info = info with { Latitude = point.Latitude, Longitude = point.Longitude };
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            // Optional EXIF is independent of the required signature and decoder checks.
        }
        return info;
    }
}
