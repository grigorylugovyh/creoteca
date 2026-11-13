using Creoteca.Render.Encoding;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Render.Tests;

public class PlatformTests
{
    static readonly PlatformProfiles Profiles = PlatformProfiles.Load(Repo.Path("platforms"));

    static Targets TargetsOf(string[] platforms, string[] formats, int[] durations) =>
        new([.. platforms], [.. formats], [.. durations]);

    [Fact]
    public void BothProfilesLoadWithSources()
    {
        foreach (var id in new[] { "yandex-direct", "vk" })
        {
            var profile = Profiles.Get(id);
            Assert.NotEmpty(profile.Sources);
            Assert.All(profile.Sources, s => Assert.StartsWith("https://", s.Url));
            Assert.Contains("1x1", profile.Formats.Keys);
            Assert.Contains("9x16", profile.Formats.Keys);
        }
    }

    [Fact]
    public void ResolvesAllAllowedCombinations()
    {
        var plan = RenderTargets.Resolve(TargetsOf(["yandex-direct", "vk"], ["1x1", "9x16"], [15, 30]), Profiles);

        Assert.Equal(8, plan.Targets.Count);
        Assert.Empty(plan.Skipped);
        var vertical = plan.Targets.Single(t => t is { Platform: "vk", Format: "9x16", Duration: 30 });
        Assert.Equal(1080, vertical.Width);
        Assert.Equal(1920, vertical.Height);
        Assert.Equal(30, vertical.Fps);
        Assert.Equal("vk-9x16-30s.mp4", vertical.FileName);
    }

    [Fact]
    public void SkipsCombinationsOutsideProfileWithReason()
    {
        var plan = RenderTargets.Resolve(TargetsOf(["yandex-direct", "vk"], ["9x16"], [45]), Profiles);

        var target = Assert.Single(plan.Targets);
        Assert.Equal("yandex-direct", target.Platform);
        var skipped = Assert.Single(plan.Skipped);
        Assert.Equal(("vk", "9x16", 45), (skipped.Platform, skipped.Format, skipped.Duration));
        Assert.Contains("30", skipped.Reason);
    }

    [Fact]
    public void SkipsDurationBelowMinimum()
    {
        var plan = RenderTargets.Resolve(TargetsOf(["yandex-direct"], ["1x1"], [3]), Profiles);

        Assert.Empty(plan.Targets);
        Assert.Single(plan.Skipped);
    }

    [Fact]
    public void SafeZoneIsUnionOfPlacements()
    {
        var zone = Profiles.Get("vk").Formats["9x16"].SafeInsets();

        Assert.Equal(0.15, zone.Top);
        Assert.Equal(0.25, zone.Bottom);
        Assert.Equal(0.10, zone.Left);
        Assert.Equal(0.20, zone.Right);
    }

    [Fact]
    public void TextKeepsADesignMarginFromTheSidesOnTopOfThePlatformZone()
    {
        var plan = RenderTargets.Resolve(TargetsOf(["vk", "yandex-direct"], ["1x1", "9x16"], [15]), Profiles);

        var square = plan.Targets.Single(t => t.Platform == "vk" && t.Format == "1x1").SafeInsets;
        Assert.Equal((0.1, 0.1, 0.15, 0.25), (square.Left, square.Right, square.Top, square.Bottom));
        var tall = plan.Targets.Single(t => t.Platform == "vk" && t.Format == "9x16").SafeInsets;
        Assert.Equal((0.1, 0.2), (tall.Left, tall.Right));
        Assert.All(plan.Targets, t => Assert.True(t.SafeInsets.Left >= 0.1 && t.SafeInsets.Right >= 0.1));
        Assert.Equal(0, Profiles.Get("vk").Formats["1x1"].SafeInsets().Left);
    }

    [Fact]
    public void MediaMatchingProfilePasses()
    {
        var target = RenderTargets.Resolve(TargetsOf(["vk"], ["1x1"], [15]), Profiles).Targets[0];
        var info = new MediaInfo("h264", "yuv420p", 1080, 1080, 30, 15.0, "aac", 10L * 1024 * 1024);

        Assert.Empty(MediaCheck.Check(info, target, Profiles.Get("vk")));
    }

    [Fact]
    public void MediaViolationsAreReported()
    {
        var target = RenderTargets.Resolve(TargetsOf(["yandex-direct"], ["1x1"], [15]), Profiles).Targets[0];
        var info = new MediaInfo("hevc", "yuv420p", 720, 720, 15, 14.0, null, 120L * 1024 * 1024);

        var problems = MediaCheck.Check(info, target, Profiles.Get("yandex-direct"));

        Assert.Contains(problems, p => p.Contains("codec"));
        Assert.Contains(problems, p => p.Contains("resolution"));
        Assert.Contains(problems, p => p.Contains("fps"));
        Assert.Contains(problems, p => p.Contains("duration"));
        Assert.Contains(problems, p => p.Contains("audio"));
        Assert.Contains(problems, p => p.Contains("size"));
    }
}
