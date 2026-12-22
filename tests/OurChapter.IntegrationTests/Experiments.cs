using Microsoft.Playwright;
using OurChapter.Infrastructure.Media;
namespace OurChapter.IntegrationTests;

public class Experiments
{
    [Fact]
    public void MimeConfusionRejected()
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB");
        Assert.True(Processor.Signature(png, "image/png"));
        Assert.False(Processor.Signature(png, "image/jpeg"));
        Assert.False(Processor.Signature(png, "video/webm"));
    }
    [Fact]
    public async Task BidiPrintExperiment()
    {
        var path = Environment.GetEnvironmentVariable("OC_BROWSER");
        Assert.SkipWhen(path == null, "Set OC_BROWSER to opt into rendering checks");
        using var runtime = await Playwright.CreateAsync();
        await using var browser = await runtime.Chromium.LaunchAsync(new() { ExecutablePath = path, Headless = true, ChromiumSandbox = true });
        var page = await browser.NewPageAsync();
        await page.SetContentAsync("<style>@page{size:A5;margin:0} body{margin:0}div{position:absolute;left:42px;top:20px;transform:rotate(5deg)}</style><div dir=auto>ذكرى Chapter 2026</div>");
        var text = page.Locator("div");
        Assert.Equal("rtl", await text.EvaluateAsync<string>("e=>getComputedStyle(e).direction"));
        var box = await text.BoundingBoxAsync();
        Assert.InRange(box!.X, 39, 45);
        Assert.True(box.Width > 45);
        var pdf = await page.PdfAsync(new() { PreferCSSPageSize = true });
        Assert.True(pdf.AsSpan().StartsWith("%PDF-"u8));
        Assert.True(pdf.Length > 3000);
        Assert.Contains("/Font", System.Text.Encoding.Latin1.GetString(pdf));
    }
}
