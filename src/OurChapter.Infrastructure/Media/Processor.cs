using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;

namespace OurChapter.Infrastructure.Media;

public sealed class Processor(OurChapterDbContext db, PrivateStorage files, IConfiguration config, TimeProvider time) : IJobHandler
{
    public string Kind => "media";
    public async Task Run(Job job, CancellationToken ct)
    {
        var asset = Found(await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).SingleOrDefaultAsync(x => x.Id == job.Target && x.UserId == job.UserId && x.SpaceId == job.SpaceId, ct));
        if (asset.State != "processing") return;
        if (!await db.Users.AnyAsync(x => x.Id == job.UserId && !x.ErasureRequested && !x.Suspended, ct)) return;
        if (job.SpaceId != null && !await db.Members.AnyAsync(x => x.UserId == job.UserId && x.SpaceId == job.SpaceId &&
            db.Spaces.Any(s => s.Id == x.SpaceId && !s.Restricted), ct)) return;
        var temp = Guid.NewGuid();
        try
        {
            await using (var dest = files.Create(temp, "tmp"))
            {
                await foreach (var chunk in db.Chunks.Where(x => x.AssetId == asset.Id).OrderBy(x => x.Offset).AsAsyncEnumerable().WithCancellation(ct))
                {
                    await using var part = files.Read(chunk.Key, "part");
                    Require(chunk.Offset == dest.Length && part.Length == chunk.Size);
                    await part.CopyToAsync(dest, ct);
                }
                Require(dest.Length == asset.Size);
            }
            var header = new byte[16];
            await using (var input = files.Read(temp, "tmp"))
            {
                await input.ReadExactlyAsync(header, ct);
                Require(Signature(header, asset.Mime), "media.signature");
                input.Position = 0;
                await Scan(input, ct);
            }
            var path = files.FilePath(temp, "tmp");
            var width = 0;
            var height = 0;
            if (asset.Kind != "attachment")
            {
                var format = asset.Mime switch
                {
                    "image/png" => "png_pipe",
                    "image/jpeg" => "jpeg_pipe",
                    "image/webp" => "webp_pipe",
                    "video/webm" => "matroska",
                    "audio/wav" => "wav",
                    "audio/ogg" => "ogg",
                    "audio/mpeg" => "mp3",
                    _ => "mov"
                };
                string[] source = ["-v", "error", "-max_alloc", "134217728", "-protocol_whitelist", "file", "-f", format, "-i", path];
                using var metadata = JsonDocument.Parse(await Execute("ffprobe", [.. source, "-show_entries", "stream=codec_type,width,height,codec_name", "-of", "json"], ct));
                var audio = asset.Kind == "audio";
                var stream = metadata.RootElement.GetProperty("streams").EnumerateArray().First(x => x.GetProperty("codec_type").GetString() == (audio ? "audio" : "video"));
                if (!audio)
                {
                    width = stream.GetProperty("width").GetInt32();
                    height = stream.GetProperty("height").GetInt32();
                    Require(width > 0 && height > 0 && (long)width * height <= 60_000_000, "media.pixels");
                }
                var variant = audio ? "sample" : "thumb";
                string[] output = audio ? ["-vn", "-t", "30", "-f", "mp3"] : ["-frames:v", "1", "-vf", "scale=640:640:force_original_aspect_ratio=decrease", "-c:v", "mjpeg", "-f", "image2"];
                await Execute("ffmpeg", ["-nostdin", "-threads", "2", .. source, .. output, files.FilePath(temp, variant)], ct);
                File.Move(files.FilePath(temp, variant), files.FilePath(asset.Id, variant), true);
            }
            File.Move(path, files.FilePath(asset.Id, "original"), true);
            asset.Process(width, height);
            db.Jobs.Add(new Job { Kind = "parts", Target = asset.Id, UserId = asset.UserId, SpaceId = asset.SpaceId, Due = time.GetUtcNow().AddHours(1) });
        }
        finally { foreach (var v in new[] { "tmp", "sample", "thumb" }) files.Remove(temp, v); }
    }

    public static bool Signature(ReadOnlySpan<byte> b, string mime) => b.Length >= 16 && mime switch
    {
        "image/jpeg" => b[0] == 255 && b[1] == 216 && b[2] == 255,
        "image/png" => b[0] == 137 && b[1..].StartsWith("PNG\r\n\u001a\n"u8),
        "image/webp" => b.StartsWith("RIFF"u8) && b[8..].StartsWith("WEBP"u8),
        "image/heic" => b[4..].StartsWith("ftypheic"u8) || b[4..].StartsWith("ftypmif1"u8),
        "video/mp4" => b[4..].StartsWith("ftyp"u8) && !b[8..].StartsWith("hei"u8),
        "video/webm" => b[0] == 26 && b[1] == 69 && b[2] == 223 && b[3] == 163,
        "audio/mpeg" => b.StartsWith("ID3"u8) || b[0] == 255 && (b[1] & 224) == 224,
        "audio/wav" => b.StartsWith("RIFF"u8) && b[8..].StartsWith("WAVE"u8),
        "audio/ogg" => b.StartsWith("OggS"u8),
        "application/pdf" => b.StartsWith("%PDF-"u8),
        _ => false
    };

    private async Task Scan(Stream input, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(config["Scanner:Host"] ?? throw new InvalidOperationException("Set Scanner:Host"), config.GetValue("Scanner:Port", 3310), ct);
        await using var wire = client.GetStream();
        await wire.WriteAsync("zINSTREAM\0"u8.ToArray(), ct);
        var frame = new byte[65540];
        int n;
        do
        {
            n = await input.ReadAsync(frame.AsMemory(4), ct);
            BinaryPrimitives.WriteInt32BigEndian(frame, n);
            await wire.WriteAsync(frame.AsMemory(0, n + 4), ct);
        } while (n > 0);
        var result = new byte[11];
        await wire.ReadExactlyAsync(result, ct);
        Require(result.AsSpan().SequenceEqual("stream: OK\0"u8), "media.quarantined");
    }

    private static async Task<string> Execute(string name, string[] args, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        var info = new ProcessStartInfo(name) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        using var registration = limit.Token.Register(() => { if (!process.HasExited) process.Kill(true); });
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
        var text = await process.StandardOutput.ReadToEndAsync(limit.Token);
        await process.WaitForExitAsync(limit.Token);
        await errors;
        Require(process.ExitCode == 0, "media.codec");
        return text;
    }
}
