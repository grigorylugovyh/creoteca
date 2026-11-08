using Creoteca.Generation.Ingest;

namespace Creoteca.Generation.Tests;

public class SiteCaptureTests
{
    [Theory]
    [InlineData(336, 200, null)]
    [InlineData(1646, 633, null)]
    [InlineData(120, 80, "too small: 120×80, the short side must be at least 150 px to fit a card or a thumbnail")]
    public void OnlyImagesTooSmallToEmbedAreRejected(int width, int height, string? reason) =>
        Assert.Equal(reason, SiteCapture.Rejection("content", width, height, 0, new CaptureOptions()));

    [Fact]
    public void LogosAreKeptWhateverTheirSize() =>
        Assert.Null(SiteCapture.Rejection("logo", 176, 40, 0, new CaptureOptions()));
}
