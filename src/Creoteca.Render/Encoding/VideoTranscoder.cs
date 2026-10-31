using System.Diagnostics;

namespace Creoteca.Render.Encoding;

public static class VideoTranscoder
{
    public static async Task TranscodeAsync(string input, string output)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var start = new ProcessStartInfo(FfmpegTools.Ffmpeg) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[]
        {
            "-y", "-hide_banner", "-loglevel", "error", "-i", input,
            "-map", "0:v:0", "-an", "-vf", "fps=30,format=yuv420p",
            "-c:v", "libvpx-vp9", "-b:v", "0", "-crf", "32", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4", "-g", "30",
            output,
        })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg exited with code {process.ExitCode}: {await stderr}");
    }
}
