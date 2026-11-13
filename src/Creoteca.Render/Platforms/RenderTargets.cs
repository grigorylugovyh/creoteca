using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Render.Platforms;

public sealed record SkippedTarget(string Platform, string Format, int Duration, string Reason);

public sealed record RenderPlan(List<RenderTarget> Targets, List<SkippedTarget> Skipped);

public static class RenderTargets
{
    public static RenderPlan Resolve(Targets targets, PlatformProfiles profiles)
    {
        var plan = new RenderPlan([], []);
        foreach (var platform in targets.Platforms)
        foreach (var format in targets.Formats)
        foreach (var duration in targets.Durations)
        {
            var reason = Reject(platform, format, duration, profiles, out var profile, out var formatProfile);
            if (reason is not null)
            {
                plan.Skipped.Add(new(platform, format, duration, reason));
                continue;
            }
            plan.Targets.Add(new(platform, format, formatProfile!.Output.Width, formatProfile.Output.Height,
                profile!.Output.Fps, duration, profile.Output.VideoBitrateKbps, profile.Output.AudioBitrateKbps, profile.Output.AudioSampleRateHz, WithMargin(formatProfile.SafeInsets())));
        }
        return plan;
    }

    static Insets WithMargin(Insets zone) =>
        zone with { Left = Math.Max(zone.Left, Validation.HardRules.TextSideMargin), Right = Math.Max(zone.Right, Validation.HardRules.TextSideMargin) };

    static string? Reject(string platform, string format, int duration, PlatformProfiles profiles, out PlatformProfile? profile, out FormatProfile? formatProfile)
    {
        formatProfile = null;
        if (!profiles.TryGet(platform, out profile!))
            return "platform has no profile";
        if (!profile.Formats.TryGetValue(format, out formatProfile))
            return $"format {format} is not allowed by the profile";
        var limits = formatProfile.Duration;
        if (limits.Min is { } min && duration < min)
            return $"duration {duration} s is below the minimum {min} s";
        if (limits.Max is { } max && duration > max)
            return $"duration {duration} s is above the maximum {max} s";
        return null;
    }
}
