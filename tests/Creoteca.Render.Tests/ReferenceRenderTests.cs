using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;
using Creoteca.Render.Platforms;

namespace Creoteca.Render.Tests;

public partial class ReferenceRenderTests
{
    static readonly string Root = Path.Combine(Path.GetTempPath(), $"creoteca-reference-{Guid.NewGuid():N}");

    static string ReferenceJson() => File.ReadAllText(Repo.Path("fixtures/scenes/reference-5.json"));

    static async Task<string> Ffmpeg(params string[] args)
    {
        var start = new ProcessStartInfo(FfmpegTools.Ffmpeg) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, stderr);
        return stderr;
    }

    static async Task<byte[]> ExtractFrame(string mp4, int index)
    {
        var png = Path.Combine(Root, $"{Path.GetFileNameWithoutExtension(mp4)}-{index}.png");
        await Ffmpeg("-y", "-hide_banner", "-loglevel", "error", "-i", mp4,
            "-vf", $"select=eq(n\\,{index}),scale=in_color_matrix=bt709:in_range=tv:out_range=pc,format=rgb24",
            "-fps_mode", "passthrough", "-frames:v", "1", png);
        return await File.ReadAllBytesAsync(png);
    }

    static async Task<double> MeanVolume(string file, double start, double duration)
    {
        var stderr = await Ffmpeg("-hide_banner", "-ss", start.ToString(CultureInfo.InvariantCulture), "-t", duration.ToString(CultureInfo.InvariantCulture),
            "-i", file, "-vn", "-af", "volumedetect", "-f", "null", "-");
        var match = MeanVolumePattern().Match(stderr);
        return match.Success ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : double.NegativeInfinity;
    }

    [GeneratedRegex(@"mean_volume: (-?[\d.]+|-inf) dB")]
    private static partial Regex MeanVolumePattern();

    [Fact]
    public async Task PreviewMatchesMp4OnControlFramesIncludingVideo()
    {
        var target = TestTargets.Get("vk", "9x16", 15);
        var mp4 = Path.Combine(Root, target.FileName);
        await SceneRenderer.RenderAsync(ReferenceJson(), Repo.Path("fixtures/scenes"), target, mp4);
        Assert.Empty(MediaCheck.Check(await MediaProbe.ProbeAsync(mp4), target, TestTargets.Profiles.Get("vk")));

        await using var session = await PlayerSession.OpenAsync(ReferenceJson(), Repo.Path("fixtures/scenes"), target);
        foreach (var frame in new[] { 0, 20, 95, 110, 135, 200, 285, 440 })
        {
            var preview = await session.CaptureAsync((double)frame / target.Fps);
            var encoded = await ExtractFrame(mp4, frame);
            var ratio = FrameAssert.DifferentPixelRatio(preview, encoded);
            Assert.True(ratio < 0.01, $"frame {frame}: {ratio:P2} of pixels differ between preview and MP4");
        }
    }

    [Fact]
    public async Task MusicIsTrimmedWithFadeOut()
    {
        var music = Path.Combine(Root, "music");
        Directory.CreateDirectory(music);
        await Ffmpeg("-y", "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "sine=frequency=330:duration=3:sample_rate=44100", Path.Combine(music, "tone.wav"));
        var doc = JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")))!.AsObject();
        doc["music"] = "tone";
        var target = TestTargets.Get("yandex-direct", "1x1", 5);
        var mp4 = Path.Combine(Root, "music-" + target.FileName);

        await SceneRenderer.RenderAsync(doc.ToJsonString(), Repo.Path("fixtures/scenes"), target, mp4, music);

        var info = await MediaProbe.ProbeAsync(mp4);
        Assert.Equal("aac", info.AudioCodec);
        Assert.InRange(info.Duration, 4.95, 5.05);
        var middle = await MeanVolume(mp4, 3.2, 0.5);
        var tail = await MeanVolume(mp4, 4.8, 0.15);
        Assert.True(middle > -30, $"middle {middle} dB");
        Assert.True(tail < middle - 10, $"tail {tail} dB, middle {middle} dB");
    }

    [Fact]
    public async Task WithoutMusicTrackIsSilent()
    {
        var target = TestTargets.Get("yandex-direct", "1x1", 5);
        var mp4 = Path.Combine(Root, "silent-" + target.FileName);

        await SceneRenderer.RenderAsync(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")), Repo.Path("fixtures/scenes"), target, mp4);

        Assert.Equal("aac", (await MediaProbe.ProbeAsync(mp4)).AudioCodec);
        Assert.True(await MeanVolume(mp4, 1, 3) < -80);
    }

    [Fact]
    public async Task MissingMusicTrackIsReported()
    {
        var doc = JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")))!.AsObject();
        doc["music"] = "absent";
        var target = TestTargets.Get("yandex-direct", "1x1", 5);

        var error = await Assert.ThrowsAsync<InvalidDocumentException>(() =>
            SceneRenderer.RenderAsync(doc.ToJsonString(), Repo.Path("fixtures/scenes"), target, Path.Combine(Root, "absent.mp4"), Repo.Path("fixtures/music")));

        Assert.Contains(error.Errors, e => e is { Code: "music.missing", Path: "/music" });
    }

    [Fact]
    public void ReferenceDocumentAllowsAllEightTargets()
    {
        var doc = Creoteca.Render.Model.SceneDocument.Parse(ReferenceJson());

        var plan = RenderTargets.Resolve(doc.Targets, TestTargets.Profiles);

        Assert.Empty(Creoteca.Render.Validation.SceneValidator.Validate(ReferenceJson()));
        Assert.Equal(8, plan.Targets.Count);
        Assert.Empty(plan.Skipped);
    }
}
