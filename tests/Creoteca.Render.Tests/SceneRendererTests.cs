using Creoteca.Render.Encoding;
using Creoteca.Render.Platforms;

namespace Creoteca.Render.Tests;

public class SceneRendererTests
{
    [Fact]
    public async Task RendersFixtureToMp4MatchingProfile()
    {
        var target = TestTargets.Get("vk", "1x1", 15);
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", target.FileName);

        await SceneRenderer.RenderAsync(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")), Repo.Path("fixtures/scenes"), target, output);

        var info = await MediaProbe.ProbeAsync(output);
        Assert.Equal("yuv420p", info.PixelFormat);
        Assert.Empty(MediaCheck.Check(info, target, TestTargets.Profiles.Get("vk")));
    }

    [Fact]
    public async Task InvalidDocumentIsNotRendered()
    {
        var target = TestTargets.Get("vk", "1x1", 15);
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", "invalid.mp4");
        var json = File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")).Replace("\"Заказать\"", "\"Заказать прямо сейчас со скидкой\"");

        var error = await Assert.ThrowsAsync<InvalidDocumentException>(() => SceneRenderer.RenderAsync(json, Repo.Path("fixtures/scenes"), target, output));

        Assert.Contains(error.Errors, e => e.Code == "text.tooLong");
        Assert.False(File.Exists(output));
    }
}
