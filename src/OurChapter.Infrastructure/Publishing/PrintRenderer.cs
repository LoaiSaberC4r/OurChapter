using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using OurChapter.Application.Publishing;
using OurChapter.Infrastructure.Media;
using OurChapter.Infrastructure.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Writer;
using static System.FormattableString;
namespace OurChapter.Infrastructure.Publishing;

public sealed class PrintRenderer(OurChapterDbContext db, Actor actor, IPrivateVolume files, IConfiguration config, IQrEncoder encoder,
    Application.Library.StorageLimits limits, MediaToolOptions tools, WorkerOptions workerOptions, Application.Library.IStorageCapacity capacity,
    ILogger<PrintRenderer> logger)
{
    private static readonly System.Diagnostics.DiagnosticListener Phases = new("OurChapter.Print");

    private static void Mark(string phase, long scratchBytes = 0)
    {
        if (Phases.IsEnabled(phase)) Phases.Write(phase, scratchBytes);
    }

    public static bool BelowPrintResolution(int width, int height, double boxWidthMm, double boxHeightMm, bool fullSize, int thumbnail = 480, Appearance? crop = null)
    {
        if (width <= 0 || height <= 0 || boxWidthMm <= 0 || boxHeightMm <= 0) return true;
        var mmPerOriginalPixel = (crop?.Fit == "cover"
            ? Math.Max(boxWidthMm / width, boxHeightMm / height)
            : Math.Min(boxWidthMm / width, boxHeightMm / height)) * (crop?.Zoom ?? 1);
        var fraction = fullSize ? 1 : Math.Min(1, (double)thumbnail / Math.Max(width, height));
        return 25.4 * fraction / mmPerOriginalPixel < 300 - 1e-7;
    }

    private static void Artwork(StringBuilder html, Element element)
    {
        var primitive = element.Primitive();
        // Only fixed, local paths. All coordinates are relative to the saved box.
        var path = primitive switch
        {
            "rectangle" => "M0 0H100V100H0Z",
            "ellipse" => "M0 50a50 50 0 1 0 100 0a50 50 0 1 0 -100 0",
            "triangle" => "M50 0L100 100H0Z",
            "diamond" => "M50 0L100 50L50 100L0 50Z",
            "star" => "M50 0L62 35L100 36L70 59L81 96L50 74L19 96L30 59L0 36L38 35Z",
            "heart" => "M50 100C45 90 0 59 0 29C0 0 32 -10 50 16C68 -10 100 0 100 29C100 59 55 90 50 100Z",
            "flourish" => "M0 50Q32 0 50 50Q68 100 100 50Q68 74 50 50Q32 26 0 50Z",
            "frame" => "M0 0H100V100H0ZM4 4H96V96H4Z",
            "oval-frame" => "M0 50a50 50 0 1 0 100 0a50 50 0 1 0 -100 0M4 50a46 46 0 1 0 92 0a46 46 0 1 0 -92 0",
            _ => null
        };
        if (path != null)
            html.Append("<svg viewBox='0 0 100 100' preserveAspectRatio='none' style='position:absolute;inset:0;width:100%;height:100%'><path fill='currentColor' fill-rule='evenodd' d='")
                .Append(path).Append("'/></svg>");
        var literal = element.Text ?? (primitive == null || primitive == "frame" && element.Icon != "rectangle" ? element.Icon : null);
        if (!string.IsNullOrEmpty(literal))
            html.Append("<span style='position:relative'>").Append(WebUtility.HtmlEncode(literal)).Append("</span>");
    }

    // The page remains offline with scripts disabled. Only pre-authorized
    // private files enter this isolated context. No filesystem URL handler.
    private static async Task PrintPart(IBrowser browser, string html,
        Dictionary<string, (string Path, string Mime)> images, Stream destination, CancellationToken ct)
    {
        await using var context = await browser.NewContextAsync(new() { JavaScriptEnabled = false, Offline = true }).WaitAsync(ct);
        var page = await context.NewPageAsync().WaitAsync(ct);
        await page.RouteAsync("**/*", route => route.AbortAsync()).WaitAsync(ct);
        await page.SetContentAsync(html).WaitAsync(ct);
        Mark("print.dom");
        var protocol = await context.NewCDPSessionAsync(page).WaitAsync(ct);

        async Task<System.Text.Json.JsonElement> Send(string method, Dictionary<string, object>? parameters = null) =>
            await protocol.SendAsync(method, parameters).WaitAsync(ct) ?? throw new InvalidDataException("Missing browser result.");

        if (images.Count != 0)
        {
            // Pass paths directly to Chromium, never as route bodies. Object
            // URLs share the original file across placements within this batch.
            var root = (await Send("DOM.getDocument", new() { ["depth"] = 0 })).GetProperty("root");
            var input = await Send("DOM.querySelector", new()
            {
                ["nodeId"] = root.GetProperty("nodeId").GetInt32(), ["selector"] = "input[type=file]"
            });
            await Send("DOM.setFileInputFiles", new()
            {
                ["nodeId"] = input.GetProperty("nodeId").GetInt32(), ["files"] = images.Values.Select(x => x.Path).ToArray()
            });
            await page.EvaluateAsync("""
                async entries => {
                    const input = document.querySelector('input');
                    const urls = new Map(entries.map(([key, mime], i) => {
                        const file = input.files[i];
                        return [key, URL.createObjectURL(file.slice(0, file.size, mime))];
                    }));
                    input.remove();
                    for (const image of document.querySelectorAll('[data-asset]'))
                        image.src = urls.get(image.dataset.asset);
                    await Promise.all(Array.from(document.images, image => image.decode()));
                }
                """, images.Select(pair => new[] { pair.Key, pair.Value.Mime }).ToArray()).WaitAsync(ct);
        }
        if (!await page.EvaluateAsync<bool>("Array.from(document.images).every(i => i.complete && i.naturalWidth > 0)").WaitAsync(ct))
            throw new InvalidDataException("Missing printable image.");

        // Match Playwright's print defaults. Limit each base64 message to
        // 32 KiB and close the context before PdfPig opens the seekable part.
        Mark("print.loaded");
        var result = await Send("Page.printToPDF", new()
        {
            ["transferMode"] = "ReturnAsStream", ["printBackground"] = true, ["preferCSSPageSize"] = true,
            ["paperWidth"] = 8.5, ["paperHeight"] = 11, ["generateTaggedPDF"] = false,
            ["marginTop"] = 0, ["marginRight"] = 0, ["marginBottom"] = 0, ["marginLeft"] = 0
        });
        Mark("print.rendered");
        var handle = result.GetProperty("stream").GetString() ?? throw new InvalidDataException();
        var args = new Dictionary<string, object> { ["handle"] = handle, ["size"] = 24 * 1024 };
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = await Send("IO.read", args);
            var data = chunk.GetProperty("data");
            if (!data.ValueEquals(""))
            {
                if (!chunk.GetProperty("base64Encoded").GetBoolean()) throw new InvalidDataException();
                await destination.WriteAsync(data.GetBytesFromBase64(), ct);
            }
            if (chunk.GetProperty("eof").GetBoolean()) break;
        }
        await Send("IO.close", new() { ["handle"] = handle });
    }

    public async Task<string?> Render(Design design, PrintSettings options, string path, CancellationToken ct)
    {
        Mark("print.start");
        var pages = design.Pages.Where(p => (options.IncludeCovers != false || p.Details?.CoverSide == null) && (options.Pages == null || options.Pages.Contains(p.Id))).ToArray();
        var ids = pages.SelectMany(p => p.Elements).Where(e => e.Kind is "photo" or "video").Select(e => e.Media!.Value).Distinct().ToArray();
        var assets = await db.Assets.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Scope == "shared" && ids.Contains(x.Id) && x.State == "ready" && x.Deleted == null)
            .ToDictionaryAsync(x => x.Id, ct);
        var images = new Dictionary<string, (string Path, string Mime)>();
        var qrIds = pages.SelectMany(p => p.Elements).Select(e => e.Qr).OfType<Guid>().Distinct().ToArray();
        var codes = await Application.Publishing.Publishing.EligibleCodes(db, actor.Space, qrIds).AsNoTracking().ToDictionaryAsync(q => q.Id, ct);
        var (w, h) = options.Size switch { "A4" => (210, 297), "A5" => (148, 210), _ => (210, 210) };
        if (options.Landscape) (w, h) = (h, w);
        var html = new StringBuilder("<!DOCTYPE html><meta charset=utf-8><meta http-equiv=Content-Security-Policy content=\"default-src 'none'; img-src data: blob:; style-src 'unsafe-inline'\">");
        html.Append($"<style>@page{{size:{w}mm {h}mm;margin:0}}body{{margin:0}}section{{break-after:page;position:relative;width:{w}mm;height:{h}mm;overflow:hidden}}section:last-child{{break-after:auto}}img{{width:100%;height:100%;object-fit:contain}}div{{position:absolute;overflow:hidden;white-space:pre-wrap;overflow-wrap:anywhere}}</style><input type=file multiple hidden>");
        var header = html.Length;
        bool warn = false;
        int number = 0, batchPages = 0;
        long pixels = 0;
        var lowResource = workerOptions.Profile == HostingProfile.LowResource;
        var chromiumPath = tools.ResolveChromium(config);
        if (PortablePathResolver.IsFilesystemPath(chromiumPath) && !File.Exists(chromiumPath))
        {
            logger.LogWarning("External tool {Tool} is unavailable because the configured executable was not found.", "chromium");
            throw new InvalidOperationException("External tool 'chromium' is unavailable because the configured executable was not found.");
        }

        var launchOptions = new BrowserTypeLaunchOptions
        {
            ExecutablePath = chromiumPath,
            ChromiumSandbox = true,
            Headless = true,
            Timeout = 60_000,
            Args = lowResource
                ? ["--disable-dev-shm-usage", "--disable-gpu", "--disable-extensions", "--disable-background-networking", "--renderer-process-limit=1"]
                : null
        };
        var maxBatchPages = lowResource ? 8 : 32;
        var maxBatchPixels = lowResource ? 16_000_000L : 48_000_000L;
        IPlaywright runtime;
        IBrowser browser;
        try
        {
            runtime = await Playwright.CreateAsync();
            try
            {
                browser = await runtime.Chromium.LaunchAsync(launchOptions);
            }
            catch
            {
                runtime.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("External tool {Tool} failed to launch ({ErrorType}).", "chromium", ex.GetType().Name);
            throw;
        }
        using var ownedRuntime = runtime;
        await using var ownedBrowser = browser;
        Mark("print.browser");
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using var writer = new PdfDocumentBuilder(output, disposeStream: false);
        var copy = new PdfDocumentBuilder.AddPageOptions { KeepAnnotations = true };

        // Release each browser context and its decoded images before starting the
        // next group. A single canvas stays intact for stacking and font shaping.
        async Task Flush()
        {
            ct.ThrowIfCancellationRequested();
            await using var spool = new FileStream(files.FilePath(Guid.NewGuid(), "tmp"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            await PrintPart(browser, html.ToString(), images, spool, ct);
            await capacity.EnsureAvailable(checked(output.Length + spool.Length * 2), ct);
            Mark("print.spooled", output.Length + spool.Length);
            spool.Position = 0;
            using var part = PdfDocument.Open(spool);
            if (part.NumberOfPages != batchPages) throw new InvalidDataException("Unexpected printed page count.");
            for (var p = 1; p <= batchPages; p++)
            {
                ct.ThrowIfCancellationRequested();
                writer.AddPage(part, p, copy);
            }
            Mark("print.merged", output.Length + spool.Length);
            html.Length = header;
            images.Clear();
            batchPages = 0;
            pixels = 0;
        }
        foreach (var page in pages)
        {
            var printed = page.Elements.Where(e => e.Print && e.Style?.Hidden != true && e.Kind is "photo" or "video")
                .Select(e => e.Media!.Value).Distinct().Where(assets.ContainsKey).ToArray();
            long Cost(Guid id) => options.HighQuality && assets[id].Kind == "photo"
                ? (long)assets[id].Width * assets[id].Height : (long)limits.Thumbnail * limits.Thumbnail;
            var extra = printed.Where(id => !images.ContainsKey(id.ToString("N"))).Sum(Cost);
            if (batchPages != 0 && (batchPages >= maxBatchPages || pixels + extra > maxBatchPixels || html.Length > 2_000_000))
            {
                await Flush();
                extra = printed.Sum(Cost);
            }
            pixels += extra;
            batchPages++;
            var scale = Math.Min((double)w / page.Width, (double)h / page.Height);
            page.Validate();
            html.Append($"<section style='background:{page.Background ?? "#ffffff"}'>");
            foreach (var element in page.Elements.OrderBy(e => e.Layer))
            {
                ct.ThrowIfCancellationRequested();
                if (!element.Print || element.Style?.Hidden == true || element.Kind == "qr" && options.IncludeQr == false || element.Kind == "note" && element.PrintFallback == null) continue;
                var x = (w - page.Width * scale) / 2 + element.X * scale;
                var y = (h - page.Height * scale) / 2 + element.Y * scale;
                var style = element.Style;
                var extraStyle = style == null ? "" : Invariant($"opacity:{style.Opacity};border-radius:{style.Radius * scale}mm;line-height:{style.LineHeight};letter-spacing:{style.Spacing * scale}mm;box-shadow:{(style.Shadow ? "0 1mm 3mm #0003" : "none")};");
                if (element.Panorama)
                    extraStyle += element.X == 0 ? "clip-path:inset(0 50% 0 0);" : "clip-path:inset(0 0 0 50%);";
                html.Append(Invariant($"<div dir='{style?.Direction ?? "auto"}' style='left:{x}mm;top:{y}mm;width:{element.Width * scale}mm;height:{element.Height * scale}mm;transform:rotate({element.Rotation}deg) scale({(style?.FlipX == true ? -1 : 1)},{(style?.FlipY == true ? -1 : 1)});color:{element.Color ?? "#111111"};font:{(element.Italic ? "italic " : "")}{(element.Bold ? "bold " : "")}{element.FontSize * scale}mm {element.Font ?? "sans-serif"};text-align:{element.Alignment};{extraStyle}'>"));
                if (element.Link != null) html.Append("<a style='color:inherit;text-decoration:none;display:block;height:100%' href=\"").Append(WebUtility.HtmlEncode(element.Link)).Append("\">");
                if (element.Kind is "photo" or "video")
                {
                    if (assets.TryGetValue(element.Media!.Value, out var asset))
                    {
                        var heic = asset.Mime == "image/heic";
                        var high = options.HighQuality && asset.Kind == "photo" && (!heic || File.Exists(files.FilePath(asset.Id, "print")));
                        Require(!options.HighQuality || asset.Kind != "photo" || high, "media.unavailable", 409);
                        var mime = high && !heic ? asset.Mime : "image/jpeg";
                        if (BelowPrintResolution(asset.Width, asset.Height, element.Width * scale, element.Height * scale, high, limits.Thumbnail, style))
                            warn = true;
                        var url = asset.Id.ToString("N");
                        images[url] = (files.FilePath(high ? asset.Id : asset.PreviewKey ?? asset.Id, high ? heic ? "print" : "original" : "thumb"), mime);
                        if (style != null)
                            html.Append(Invariant($"<img style='object-fit:{style.Fit};object-position:{style.PanX * 100}% {style.PanY * 100}%;transform-origin:{style.PanX * 100}% {style.PanY * 100}%;transform:scale({style.Zoom})' data-asset='")).Append(url).Append("'>");
                        else html.Append("<img data-asset='").Append(url).Append("'>");
                    }
                    else html.Append("▧");
                }
                else if (element.Kind == "qr")
                {
                    var code = Found(codes.GetValueOrDefault(element.Qr!.Value));
                    Require(element.Width * scale >= 25 && x >= 0 && y >= 0 &&
                        x + element.Width * scale <= w + 1e-7 && y + element.Height * scale <= h + 1e-7, "qr.invalid");
                    using var stream = encoder.Encode(code.Id, Math.Max(8, code.Scale), code.Color);
                    if (stream is not MemoryStream buffer || !buffer.TryGetBuffer(out var bytes))
                        throw new InvalidDataException("Invalid QR buffer.");
                    html.Append("<img style='width:100%;height:100%' src='data:image/png;base64,")
                        .Append(Convert.ToBase64String(bytes.Array!, bytes.Offset, bytes.Count)).Append("'>");
                }
                else if (element.Kind is "frame" or "shape" or "sticker" or "decoration") Artwork(html, element);
                else html.Append(WebUtility.HtmlEncode(element.PrintFallback ?? element.Text ?? element.Icon ?? (element.Kind switch
                {
                    "audio" => "♫",
                    "placeholder" => "▧",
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
        Mark("print.complete", output.Length);
        return warn ? "print.resolution" : null;
    }
}
