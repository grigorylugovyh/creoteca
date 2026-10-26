using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;

namespace Creoteca.Render.Tests;

public class SceneRendererTests
{
    [Fact]
    public async Task RendersFixtureToMp4WithExpectedParameters()
    {
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", "logo-cta-1x1-15s.mp4");
        var target = new RenderTarget("1x1", 1080, 1080, 30, 15);

        await SceneRenderer.RenderAsync(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")), Repo.Path("fixtures/scenes"), target, output);

        var info = await MediaProbe.ProbeAsync(output);
        Assert.Equal("h264", info.VideoCodec);
        Assert.Equal("yuv420p", info.PixelFormat);
        Assert.Equal(1080, info.Width);
        Assert.Equal(1080, info.Height);
        Assert.Equal(30, info.Fps);
        Assert.InRange(info.Duration, 14.95, 15.05);
        Assert.Equal("aac", info.AudioCodec);
    }

    [Fact]
    public async Task InvalidDocumentIsNotRendered()
    {
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", "invalid.mp4");
        var target = new RenderTarget("1x1", 1080, 1080, 30, 15);
        var json = File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")).Replace("\"logo-cta\"", "\"freeform\"");

        var error = await Assert.ThrowsAsync<InvalidDocumentException>(() => SceneRenderer.RenderAsync(json, Repo.Path("fixtures/scenes"), target, output));

        Assert.Contains(error.Errors, e => e.Code == "block.unsupported");
        Assert.False(File.Exists(output));
    }
}
