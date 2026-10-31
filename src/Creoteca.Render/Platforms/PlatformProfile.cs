using System.Text.Json.Nodes;

namespace Creoteca.Render.Platforms;

public sealed record PlatformProfile(
    string Id,
    string Name,
    List<ProfileSource> Sources,
    PlatformRequirements Requirements,
    Dictionary<string, FormatProfile> Formats,
    OutputSettings Output);

public sealed record ProfileSource(string Url, string CheckedAt);

public sealed record PlatformRequirements(
    List<string> Containers,
    List<string> VideoCodecs,
    List<string> AudioCodecs,
    int? MaxVideoTracks,
    int? MaxAudioTracks,
    double? MaxFileSizeMb,
    double? MinFps,
    int? MaxBitrateKbps,
    int? MinShortSide,
    int? MinWidth,
    int? MinAudioSampleRateHz,
    int? MinAudioBitrateKbps,
    int? AudioChannels,
    JsonNode? TextInFrame);

public sealed record FormatProfile(DurationLimits Duration, List<SafeZone> SafeZones, FrameSize Output)
{
    public Insets SafeInsets() => new(
        SafeZones.Select(z => z.Top).DefaultIfEmpty().Max(),
        SafeZones.Select(z => z.Bottom).DefaultIfEmpty().Max(),
        SafeZones.Select(z => z.Left).DefaultIfEmpty().Max(),
        SafeZones.Select(z => z.Right).DefaultIfEmpty().Max());
}

public sealed record DurationLimits(double? Min, double? Max, List<int> Recommended);

public sealed record SafeZone(string Placement, double Top, double Bottom, double Left, double Right);

public sealed record Insets(double Top, double Bottom, double Left, double Right);

public sealed record FrameSize(int Width, int Height);

public sealed record OutputSettings(int Fps, int VideoBitrateKbps, int AudioBitrateKbps, int AudioSampleRateHz);
