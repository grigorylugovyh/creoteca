using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Creoteca.Render.Encoding;

public sealed record MediaInfo(string VideoCodec, string PixelFormat, int Width, int Height, double Fps, double Duration, string? AudioCodec, long SizeBytes);

public static class MediaProbe
{
    public static async Task<MediaInfo> ProbeAsync(string path)
    {
        var start = new ProcessStartInfo(FfmpegTools.Ffprobe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "-v", "error", "-print_format", "json", "-show_streams", "-show_format", path })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ffprobe exited with code {process.ExitCode}: {await stderr}");

        using var json = JsonDocument.Parse(await stdout);
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToList();
        var video = streams.First(s => s.GetProperty("codec_type").GetString() == "video");
        var audio = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "audio");
        var format = json.RootElement.GetProperty("format");

        return new MediaInfo(
            video.GetProperty("codec_name").GetString()!,
            video.GetProperty("pix_fmt").GetString()!,
            video.GetProperty("width").GetInt32(),
            video.GetProperty("height").GetInt32(),
            ParseRate(video.GetProperty("avg_frame_rate").GetString()!),
            double.Parse(format.GetProperty("duration").GetString()!, CultureInfo.InvariantCulture),
            audio.ValueKind == JsonValueKind.Undefined ? null : audio.GetProperty("codec_name").GetString(),
            long.Parse(format.GetProperty("size").GetString()!, CultureInfo.InvariantCulture));
    }

    static double ParseRate(string rate)
    {
        var parts = rate.Split('/');
        return double.Parse(parts[0], CultureInfo.InvariantCulture) / double.Parse(parts[1], CultureInfo.InvariantCulture);
    }
}
