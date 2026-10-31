using Creoteca.Render.Capture;

namespace Creoteca.Render.Tests;

public class PlayerSessionTests
{
    static readonly RenderTarget Square = TestTargets.Get("yandex-direct", "1x1", 15);

    static Task<PlayerSession> Open() =>
        PlayerSession.OpenAsync(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")), Repo.Path("fixtures/scenes"), Square);

    [Fact]
    public async Task FrameMatchesReference()
    {
        await using var session = await Open();

        var frame = await session.CaptureAsync(1.0);

        FrameAssert.MatchesReference(frame, "logo-cta-1x1-1.0s.png");
    }

    [Fact]
    public async Task SeekIsDeterministicInAnyOrder()
    {
        await using var session = await Open();

        var first = await session.CaptureAsync(0.5);
        await session.CaptureAsync(3.0);
        await session.CaptureAsync(0.1);
        var again = await session.CaptureAsync(0.5);

        Assert.Equal(0, FrameAssert.DifferentPixelRatio(first, again));
    }

    [Fact]
    public async Task AnimationChangesFrame()
    {
        await using var session = await Open();

        var start = await session.CaptureAsync(0.0);
        var end = await session.CaptureAsync(2.0);

        Assert.True(FrameAssert.DifferentPixelRatio(start, end) > 0.01);
    }
}
