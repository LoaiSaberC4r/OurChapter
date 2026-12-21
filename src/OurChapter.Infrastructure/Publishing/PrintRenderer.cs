using System.Text;
using System.Net;
using Microsoft.Playwright;
using OurChapter.Application.Publishing;
using OurChapter.Infrastructure.Media;
using static System.FormattableString;
namespace OurChapter.Infrastructure.Publishing;

public sealed class PrintRenderer(OurChapterDbContext db, Actor actor, PrivateStorage files, IConfiguration config)
{
    public async Task<string?> Render(Design design, PrintSettings options, string path, CancellationToken ct)
    {
        var pages = design.Pages.Where(p => options.Pages == null || options.Pages.Contains(p.Id)).ToArray();
        var ids = pages.SelectMany(p => p.Elements).Where(e => e.Kind is "photo" or "video").Select(e => e.Media!.Value).Distinct().ToArray();
        var assets = await db.Assets.AsNoTracking().Where(x => x.SpaceId == actor.Space && ids.Contains(x.Id) && x.State == "ready" && x.Deleted == null)
            .ToDictionaryAsync(x => x.Id, ct);
        Require(assets.Count == ids.Length, "media.unavailable");
        var (w, h) = options.Size switch { "A4" => (210, 297), "A5" => (148, 210), _ => (210, 210) };
        if (options.Landscape) (w, h) = (h, w);
        var html = new StringBuilder("<!DOCTYPE html><meta charset=utf-8><meta http-equiv=Content-Security-Policy content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\">");
        html.Append($"<style>@page{{size:{w}mm {h}mm;margin:0}}body{{margin:0}}section{{break-after:page;position:relative;width:{w}mm;height:{h}mm;overflow:hidden}}section:last-child{{break-after:auto}}img{{width:100%;height:100%;object-fit:contain}}div{{position:absolute;overflow:hidden;white-space:pre-wrap;overflow-wrap:anywhere}}</style>");
        bool warn = false;
        foreach (var page in pages)
        {
            var scale = Math.Min((double)w / page.Width, (double)h / page.Height);
            html.Append($"<section style='background:{page.Background ?? "#ffffff"}'>");
            foreach (var element in page.Elements.OrderBy(e => e.Layer))
            {
                ct.ThrowIfCancellationRequested();
                if (element.Kind == "note") continue;
                var x = (w - page.Width * scale) / 2 + element.X * scale;
                var y = (h - page.Height * scale) / 2 + element.Y * scale;
                html.Append(Invariant($"<div dir='auto' style='left:{x}mm;top:{y}mm;width:{element.Width * scale}mm;height:{element.Height * scale}mm;transform:rotate({element.Rotation}deg);color:{element.Color ?? "#111111"};font:{element.FontSize * scale}mm {element.Font ?? "sans-serif"};text-align:{element.Alignment}'>"));
                if (element.Link != null) html.Append("<a href=\"").Append(WebUtility.HtmlEncode(element.Link)).Append("\">");
                if (element.Kind is "photo" or "video")
                {
                    var asset = assets[element.Media!.Value];
                    var high = options.HighQuality && asset.Kind == "photo" && asset.Mime != "image/heic";
                    var mime = high ? asset.Mime : "image/jpeg";
                    if ((high ? asset.Width : Math.Min(asset.Width, 640)) < element.Width * scale / 25.4 * 200) warn = true;
                    await using var stream = files.Read(asset.Id, high ? "original" : "thumb");
                    Require(stream.Length + html.Length < 48_000_000, "print.limit");
                    var bytes = new byte[stream.Length];
                    await stream.ReadExactlyAsync(bytes, ct);
                    html.Append("<img src='data:").Append(mime).Append(";base64,").Append(Convert.ToBase64String(bytes)).Append("'>");
                }
                else html.Append(WebUtility.HtmlEncode(element.Text ?? element.Icon ?? (element.Kind == "audio" ? "♫" : "")));
                if (element.Link != null) html.Append("</a>");
                html.Append("</div>");
            }
            html.Append("</section>");
        }
        using var runtime = await Playwright.CreateAsync();
        await using var browser = await runtime.Chromium.LaunchAsync(new() { ExecutablePath = config["Rendering:Browser"], ChromiumSandbox = true, Headless = true });
        var tab = await browser.NewPageAsync(new() { JavaScriptEnabled = false, Offline = true });
        await tab.SetContentAsync(html.ToString()).WaitAsync(ct);
        await tab.PdfAsync(new() { Path = path, PrintBackground = true, PreferCSSPageSize = true }).WaitAsync(ct);
        return warn ? "print.resolution" : null;
    }
}
