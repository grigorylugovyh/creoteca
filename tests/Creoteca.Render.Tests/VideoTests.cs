using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;
using SkiaSharp;

namespace Creoteca.Render.Tests;

public sealed class FrameIndexVideo : IAsyncLifetime
{
    public const double Step = 2.8;

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"creoteca-video-{Guid.NewGuid():N}");

    public string Source => Path.Combine(Root, "source.mp4");

    public string Webm => Path.Combine(Root, "frames.webm");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Root);
        await Run(FfmpegTools.Ffmpeg, "-y", "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", "color=c=black:s=320x180:r=30:d=3",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=3",
            "-vf", $"format=rgb24,geq=r='N*{Step.ToString(CultureInfo.InvariantCulture)}':g='N*{Step.ToString(CultureInfo.InvariantCulture)}':b='N*{Step.ToString(CultureInfo.InvariantCulture)}'",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", Source);
        await VideoTranscoder.TranscodeAsync(Source, Webm);
    }

    public ValueTask DisposeAsync()
    {
        Directory.Delete(Root, true);
        return ValueTask.CompletedTask;
    }

    public static async Task Run(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, stderr);
    }
}

public class VideoTests(FrameIndexVideo video) : IClassFixture<FrameIndexVideo>
{
    const double ClipStart = 0.5;
    const double ClipEnd = 2.5;

    const string Opacities = """
        ids => ids.map(id => +getComputedStyle(document.querySelector(`[data-element-id="${id}"]`)).opacity)
        """;

    const string ScaleOf = """
        id => new DOMMatrix(getComputedStyle(document.querySelector(`[data-element-id="${id}"]`)).transform).a
        """;

    JsonObject VideoDoc()
    {
        var doc = JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")))!.AsObject();
        doc["brand"]!.AsObject().Remove("logo");
        doc["assets"] = new JsonArray(new JsonObject
        {
            ["id"] = "frames", ["kind"] = "video", ["source"] = "site", ["path"] = "frames.webm",
            ["video"] = new JsonObject { ["duration"] = 3, ["start"] = ClipStart, ["end"] = ClipEnd, ["hasAudio"] = false },
        });
        doc["scenes"] = new JsonArray(new JsonObject
        {
            ["id"] = "video", ["scriptStepId"] = "show", ["block"] = "video-clip",
            ["slots"] = new JsonObject { ["video"] = new JsonObject { ["id"] = "video-clip", ["asset"] = "frames" } },
            ["duration"] = new JsonObject { ["base"] = 4, ["min"] = 2, ["max"] = 15 },
            ["transitionIn"] = new JsonObject { ["type"] = "cut" },
        });
        return doc;
    }

    static JsonObject GalleryDoc()
    {
        var doc = JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/blocks.json")))!.AsObject();
        var scene = doc["scenes"]!.AsArray().Single(s => (string)s!["id"]! == "gallery")!.DeepClone().AsObject();
        scene["duration"] = new JsonObject { ["base"] = 5, ["min"] = 2, ["max"] = 15 };
        scene["transitionIn"] = new JsonObject { ["type"] = "cut" };
        doc["scenes"] = new JsonArray(scene);
        return doc;
    }

    static int CenterGray(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2).Red;
    }

    static int ExpectedFrame(double seconds)
    {
        var last = (int)Math.Floor(ClipEnd * 30) - 1;
        return Math.Min((int)Math.Floor((ClipStart + seconds) * 30 + 1e-6), last);
    }

    [Fact]
    public async Task TranscoderProducesVp9At30FpsWithoutAudio()
    {
        var source = Path.Combine(video.Root, "source-25.mp4");
        var output = Path.Combine(video.Root, "source-25.webm");
        await FrameIndexVideo.Run(FfmpegTools.Ffmpeg, "-y", "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=2", "-f", "lavfi", "-i", "sine=duration=2",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", source);

        await VideoTranscoder.TranscodeAsync(source, output);

        var info = await MediaProbe.ProbeAsync(output);
        Assert.Equal("vp9", info.VideoCodec);
        Assert.Equal(30, info.Fps);
        Assert.Null(info.AudioCodec);
        Assert.InRange(info.Duration, 1.9, 2.1);
    }

    [Fact]
    public async Task ImageSizeIsProbed()
    {
        var size = await MediaProbe.ImageSizeAsync(Repo.Path("fixtures/scenes/assets/photo-greenhouse.jpg"));

        Assert.Equal((1600, 1200), size);
    }

    [Fact]
    public async Task VideoSeekShowsExactFrameInAnyOrder()
    {
        await using var session = await PlayerSession.OpenAsync(VideoDoc().ToJsonString(), video.Root, TestTargets.Get("vk", "1x1", 15));

        foreach (var seconds in new[] { 1.0, 0.2, 1.7, 0.0, 1.0, 0.5333, 3.5, 0.2 })
        {
            var gray = CenterGray(await session.CaptureAsync(seconds));
            var frame = (int)Math.Round(gray / FrameIndexVideo.Step);
            Assert.True(ExpectedFrame(seconds) == frame, $"at {seconds}s expected frame {ExpectedFrame(seconds)}, got {frame} (gray {gray})");
        }
    }

    [Fact]
    public async Task GalleryShowsImagesInTurn()
    {
        await using var session = await PlayerSession.OpenAsync(GalleryDoc().ToJsonString(), Repo.Path("fixtures/scenes"), TestTargets.Get("vk", "1x1", 15));
        string[] ids = ["gallery-image-1", "gallery-image-2", "gallery-image-3"];

        int Current(double[] opacities) => Array.FindLastIndex(opacities, o => o > 0.99);

        await session.SeekAsync(2.0);
        Assert.Equal(0, Current(await session.EvaluateAsync<double[]>(Opacities, ids)));
        await session.SeekAsync(7.0);
        Assert.Equal(1, Current(await session.EvaluateAsync<double[]>(Opacities, ids)));
        await session.SeekAsync(12.0);
        Assert.Equal(2, Current(await session.EvaluateAsync<double[]>(Opacities, ids)));
    }

    [Fact]
    public async Task KenBurnsZoomsSlowly()
    {
        await using var session = await PlayerSession.OpenAsync(GalleryDoc().ToJsonString(), Repo.Path("fixtures/scenes"), TestTargets.Get("vk", "1x1", 15));

        await session.SeekAsync(0.5);
        var early = await session.EvaluateAsync<double>(ScaleOf, "gallery-image-1");
        await session.SeekAsync(4.5);
        var late = await session.EvaluateAsync<double>(ScaleOf, "gallery-image-1");

        Assert.True(late > early + 0.03, $"scale {early} -> {late}");
    }
}
