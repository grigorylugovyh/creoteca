using Creoteca.Generation.Ingest;

namespace Creoteca.Generation.Tests;

public class SiteCaptureTests
{
    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"642\" height=\"97\" viewBox=\"0 0 321 48.5\">", 642, 97)]
    [InlineData("<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 600 100\">", 600, 100)]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100%\" viewBox=\"10 10 300,150\">", 300, 150)]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120px\" height=\"40px\">", 120, 40)]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\">", null, null)]
    public void SvgSizeComesFromItsSizeOrItsViewBox(string svg, int? width, int? height) =>
        Assert.Equal(width is null ? null : (width.Value, height!.Value), SiteCapture.SvgSize(svg + "<rect/></svg>"));

    [Theory]
    [InlineData(336, 200, null)]
    [InlineData(1646, 633, null)]
    [InlineData(120, 80, "too small: 120×80, the short side must be at least 150 px to fit a card or a thumbnail")]
    public void OnlyImagesTooSmallToEmbedAreRejected(int width, int height, string? reason) =>
        Assert.Equal(reason, SiteCapture.Rejection("content", width, height, 0, new CaptureOptions()));

    const string Forbidden = """
        <html><body><h1>Forbidden</h1><p>Datetime: 2026-12-01 07:53:53 +0000</p><p>IP: 183.80.142.128</p>
        <p>If you are not a bot, please copy the report and send it to our support team.</p><button>Copy</button></body></html>
        """;

    static readonly string Landing = $"""
        <html><body><h1>Спа в центре города</h1><p>{string.Join(" ", Enumerable.Repeat("Массаж лица и тела, спа-программы для двоих.", 12))}</p>
        <img src="/spa.jpg" width="800"></body></html>
        """;

    [Theory]
    [InlineData(403, false, "403")]
    [InlineData(404, true, "404")]
    [InlineData(200, false, "almost no text")]
    [InlineData(200, true, null)]
    public void BlockedOrEmptyPageIsNotASite(int status, bool landing, string? reason)
    {
        var page = PageExtractor.Extract(landing ? Landing : Forbidden, new Uri("https://example.ru/"));

        var unusable = SiteCapture.Unusable(status, page);

        if (reason is null)
            Assert.Null(unusable);
        else
            Assert.Contains(reason, unusable);
    }

    [Fact]
    public void LogosAreKeptWhateverTheirSize() =>
        Assert.Null(SiteCapture.Rejection("logo", 176, 40, 0, new CaptureOptions()));
}
