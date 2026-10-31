using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;

namespace Creoteca.Render.Platforms;

public static class MediaCheck
{
    const double DurationTolerance = 0.05;

    public static List<string> Check(MediaInfo info, RenderTarget target, PlatformProfile profile)
    {
        var r = profile.Requirements;
        var problems = new List<string>();

        if (!r.VideoCodecs.Contains(info.VideoCodec))
            problems.Add($"video codec {info.VideoCodec} is not allowed");
        if (info.Width != target.Width || info.Height != target.Height)
            problems.Add($"resolution {info.Width}x{info.Height} differs from target {target.Width}x{target.Height}");
        if (r.MinShortSide is { } minSide && Math.Min(info.Width, info.Height) < minSide)
            problems.Add($"resolution {info.Width}x{info.Height} is below the minimum {minSide}p");
        if (r.MinWidth is { } minWidth && info.Width < minWidth)
            problems.Add($"resolution width {info.Width} is below the minimum {minWidth}");
        if (Math.Abs(info.Fps - target.Fps) > 0.01)
            problems.Add($"fps {info.Fps} differs from target {target.Fps}");
        if (r.MinFps is { } minFps && info.Fps < minFps)
            problems.Add($"fps {info.Fps} is below the minimum {minFps}");
        if (Math.Abs(info.Duration - target.Duration) > DurationTolerance)
            problems.Add($"duration {info.Duration:0.00} s differs from target {target.Duration} s");
        if (info.AudioCodec is null)
            problems.Add("audio track is missing");
        else if (!r.AudioCodecs.Contains(info.AudioCodec))
            problems.Add($"audio codec {info.AudioCodec} is not allowed");
        if (r.MaxFileSizeMb is { } maxMb && info.SizeBytes > maxMb * 1024 * 1024)
            problems.Add($"file size {info.SizeBytes / 1024.0 / 1024:0.0} MB is above the limit {maxMb} MB");

        return problems;
    }
}
