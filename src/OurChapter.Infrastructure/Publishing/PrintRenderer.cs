using System.Text;
using System.Net;
using Microsoft.Playwright;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Writer;
using OurChapter.Application.Publishing;
using OurChapter.Infrastructure.Media;
using static System.FormattableString;
namespace OurChapter.Infrastructure.Publishing;

public sealed class PrintRenderer(OurChapterDbContext db, Actor actor, PrivateStorage files, IConfiguration config, IQrEncoder encoder)
{
    public static bool BelowPrintResolution(int width, int height, double boxWidthMm, double boxHeightMm, bool fullSize)
    {
        if (width <= 0 || height <= 0 || boxWidthMm <= 0 || boxHeightMm <= 0) return true;
        // The renderer uses object-fit:contain. Only one side fills the box.
        var mmPerOriginalPixel = Math.Min(boxWidthMm / width, boxHeightMm / height);
        var fraction = fullSize ? 1 : Math.Min(1, 640d / Math.Max(width, height));
        return 25.4 * fraction / mmPerOriginalPixel < 300 - 1e-7;
    }

    public async Task<string?> Render(Design design, PrintSettings options, string path, CancellationToken ct)
    {
        var pages = design.Pages.Where(p => options.Pages == null || options.Pages.Contains(p.Id)).ToArray();
        var ids = pages.SelectMany(p => p.Elements).Where(e => e.Kind is "photo" or "video").Select(e => e.Media!.Value).Distinct().ToArray();
        var assets = await db.Assets.AsNoTracking().Where(x => x.SpaceId == actor.Space && ids.Contains(x.Id) && x.State == "ready" && x.Deleted == null)
            .ToDictionaryAsync(x => x.Id, ct);
        var images = new Dictionary<string, (string Path, string Mime)>();
        var qrIds = pages.SelectMany(p => p.Elements).Select(e => e.Qr).OfType<Guid>().Distinct().ToArray();
        var codes = await Application.Publishing.Publishing.EligibleCodes(db, actor.Space, qrIds).AsNoTracking().ToDictionaryAsync(q => q.Id, ct);
        var (w, h) = options.Size switch { "A4" => (210, 297), "A5" => (148, 210), _ => (210, 210) };
        if (options.Landscape) (w, h) = (h, w);
        var html = new StringBuilder("<!DOCTYPE html><meta charset=utf-8><meta http-equiv=Content-Security-Policy content=\"default-src 'none'; img-src data: https://objects.invalid; style-src 'unsafe-inline'\">");
        html.Append($"<style>@page{{size:{w}mm {h}mm;margin:0}}body{{margin:0}}section{{break-after:page;position:relative;width:{w}mm;height:{h}mm;overflow:hidden}}section:last-child{{break-after:auto}}img{{width:100%;height:100%;object-fit:contain}}div{{position:absolute;overflow:hidden;white-space:pre-wrap;overflow-wrap:anywhere}}</style>");
        var header = html.Length;
        bool warn = false;
        int number = 0, batchPages = 0;
        long pixels = 0;
        using var runtime = await Playwright.CreateAsync();
        await using var browser = await runtime.Chromium.LaunchAsync(new() { ExecutablePath = config["Rendering:Browser"], ChromiumSandbox = true, Headless = true });
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using var writer = new PdfDocumentBuilder(output, disposeStream: false);
        var copy = new PdfDocumentBuilder.AddPageOptions { KeepAnnotations = true };

        // Release each browser context and its decoded images before starting the
        // next group. A single canvas stays intact for stacking and font shaping.
        async Task Flush()
        {
            await using var context = await browser.NewContextAsync(new() { JavaScriptEnabled = false, Offline = true });
            var tab = await context.NewPageAsync();
            await tab.RouteAsync("**/*", route => images.TryGetValue(route.Request.Url, out var image)
                ? route.FulfillAsync(new() { Path = image.Path, ContentType = image.Mime })
                : route.AbortAsync());
            await tab.SetContentAsync(html.ToString()).WaitAsync(ct);
            if (!await tab.EvaluateAsync<bool>("Array.from(document.images).every(i => i.complete && i.naturalWidth > 0)").WaitAsync(ct))
                throw new InvalidDataException("Missing printable image.");
            var data = await tab.PdfAsync(new() { PrintBackground = true, PreferCSSPageSize = true }).WaitAsync(ct);
            using var part = PdfDocument.Open(data);
            if (part.NumberOfPages != batchPages) throw new InvalidDataException("Unexpected printed page count.");
            for (var p = 1; p <= batchPages; p++)
            {
                ct.ThrowIfCancellationRequested();
                writer.AddPage(part, p, copy);
            }
            html.Length = header;
            images.Clear();
            batchPages = 0;
            pixels = 0;
        }
        foreach (var page in pages)
        {
            var pagePixels = page.Elements.Where(e => e.Print && e.Kind is "photo" or "video")
                .Select(e => e.Media!.Value).Distinct().Where(assets.ContainsKey)
                .Sum(id => options.HighQuality && assets[id].Kind == "photo"
                    ? (long)assets[id].Width * assets[id].Height : 640L * 640);
            if (batchPages != 0 && (batchPages >= 32 || pixels + pagePixels > 48_000_000 || html.Length > 2_000_000))
                await Flush();
            pixels += pagePixels;
            batchPages++;
            var scale = Math.Min((double)w / page.Width, (double)h / page.Height);
            html.Append($"<section style='background:{page.Background ?? "#ffffff"}'>");
            foreach (var element in page.Elements.OrderBy(e => e.Layer))
            {
                ct.ThrowIfCancellationRequested();
                if (!element.Print || element.Kind == "note" && element.PrintFallback == null) continue;
                var x = (w - page.Width * scale) / 2 + element.X * scale;
                var y = (h - page.Height * scale) / 2 + element.Y * scale;
                html.Append(Invariant($"<div dir='auto' style='left:{x}mm;top:{y}mm;width:{element.Width * scale}mm;height:{element.Height * scale}mm;transform:rotate({element.Rotation}deg);color:{element.Color ?? "#111111"};font:{(element.Italic ? "italic " : "")}{(element.Bold ? "bold " : "")}{element.FontSize * scale}mm {element.Font ?? "sans-serif"};text-align:{element.Alignment}'>"));
                if (element.Link != null) html.Append("<a href=\"").Append(WebUtility.HtmlEncode(element.Link)).Append("\">");
                if (element.Kind is "photo" or "video")
                {
                    if (assets.TryGetValue(element.Media!.Value, out var asset))
                    {
                        var heic = asset.Mime == "image/heic";
                        var high = options.HighQuality && asset.Kind == "photo" && (!heic || File.Exists(files.FilePath(asset.Id, "print")));
                        var mime = high && !heic ? asset.Mime : "image/jpeg";
                        if (BelowPrintResolution(asset.Width, asset.Height, element.Width * scale, element.Height * scale, high))
                            warn = true;
                        var url = "https://objects.invalid/" + asset.Id;
                        images[url] = (files.FilePath(high ? asset.Id : asset.PreviewKey ?? asset.Id, high ? heic ? "print" : "original" : "thumb"), mime);
                        html.Append("<img src='").Append(url).Append("'>");
                    }
                    else html.Append("▧");
                }
                else if (element.Kind == "qr")
                {
                    var code = Found(codes.GetValueOrDefault(element.Qr!.Value));
                    Require(element.Width * scale >= 25, "qr.invalid");
                    using var stream = encoder.Encode(code.Id, Math.Max(8, code.Scale), code.Color);
                    using var bytes = new MemoryStream();
                    await stream.CopyToAsync(bytes, ct);
                    html.Append("<img style='width:100%;height:100%' src='data:image/png;base64,").Append(Convert.ToBase64String(bytes.ToArray())).Append("'>");
                }
                else html.Append(WebUtility.HtmlEncode(element.PrintFallback ?? element.Text ?? element.Icon ?? (element.Kind switch
                {
                    "audio" => "♫",
                    "frame" => "□",
                    "shape" => "■",
                    "placeholder" => "▧",
                    "sticker" => "★",
                    _ => ""
                })));
                if (element.Link != null) html.Append("</a>");
                html.Append("</div>");
                if (element.Kind == "qr" && !string.IsNullOrWhiteSpace(element.Text))
                {
                    var labelY = y + element.Height * scale;
                    html.Append(Invariant($"<div dir='auto' style='left:{x}mm;top:{labelY}mm;width:{element.Width * scale}mm;text-align:center;font-size:9pt'>"));
                    html.Append(WebUtility.HtmlEncode(element.Text)).Append("</div>");
                }
            }
            number++;
            if (options.PageNumbers) html.Append($"<footer style='position:absolute;bottom:2mm;width:100%;text-align:center;font-size:9pt'>{number}</footer>");
            html.Append("</section>");
        }
        if (batchPages > 0) await Flush();
        return warn ? "print.resolution" : null;
    }
}
