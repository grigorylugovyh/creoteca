using System.Diagnostics;
using System.Globalization;
using Creoteca.Render.Capture;

namespace Creoteca.Render.Encoding;

public sealed class Mp4Encoder : IAsyncDisposable
{
    readonly Process process;
    readonly Task<string> stderr;

    Mp4Encoder(Process process)
    {
        this.process = process;
        stderr = process.StandardError.ReadToEndAsync();
    }

    const double MusicFadeOut = 1.0;

    public static Mp4Encoder Start(string outputPath, RenderTarget target, string? musicPath = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var fps = target.Fps.ToString(CultureInfo.InvariantCulture);
        var fadeStart = Math.Max(target.Duration - MusicFadeOut, 0).ToString(CultureInfo.InvariantCulture);
        string[] audioInput = musicPath is null
            ? ["-f", "lavfi", "-i", $"anullsrc=channel_layout=stereo:sample_rate={target.AudioSampleRateHz}"]
            : ["-stream_loop", "-1", "-i", musicPath];
        string[] audioFilter = musicPath is null
            ? []
            : ["-af", $"aresample={target.AudioSampleRateHz},afade=t=out:st={fadeStart}:d={MusicFadeOut.ToString(CultureInfo.InvariantCulture)}", "-ac", "2"];
        var start = new ProcessStartInfo(FfmpegTools.Ffmpeg)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        string[] args =
        [
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "image2pipe", "-framerate", fps, "-c:v", "png", "-i", "-",
            ..audioInput,
            "-map", "0:v", "-map", "1:a",
            ..audioFilter,
            "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
            "-c:v", "libx264", "-preset", "medium", "-r", fps,
            "-b:v", $"{target.VideoBitrateKbps}k", "-maxrate", $"{target.VideoBitrateKbps}k", "-bufsize", $"{target.VideoBitrateKbps * 2}k",
            "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
            "-c:a", "aac", "-b:a", $"{target.AudioBitrateKbps}k",
            "-t", target.Duration.ToString(CultureInfo.InvariantCulture),
            "-movflags", "+faststart",
            outputPath,
        ];
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        return new Mp4Encoder(Process.Start(start)!);
    }

    public async Task WriteFrameAsync(byte[] png) =>
        await process.StandardInput.BaseStream.WriteAsync(png);

    public async Task CompleteAsync()
    {
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg exited with code {process.ExitCode}: {await stderr}");
    }

    public ValueTask DisposeAsync()
    {
        if (!process.HasExited)
            process.Kill();
        process.Dispose();
        return ValueTask.CompletedTask;
    }
}
