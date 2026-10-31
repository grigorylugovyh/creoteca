using System.Text.Json;
using System.Text.Json.Nodes;

namespace Creoteca.Render.Model;

public sealed record SceneDocument(int SchemaVersion, Brand Brand, List<Asset> Assets, List<Scene> Scenes, Targets Targets, string? Music = null)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static SceneDocument Parse(string json) =>
        JsonSerializer.Deserialize<SceneDocument>(json, JsonOptions) ?? throw new JsonException("Empty document");

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}

public sealed record Brand(Palette Palette, string Fonts, string? Logo);

public sealed record Palette(string Background, string Text, string Accent);

public sealed record Asset(string Id, string Kind, string Source, string Path, VideoInfo? Video);

public sealed record VideoInfo(double Duration, double Start, double End, bool HasAudio);

public sealed record Scene(
    string Id,
    string ScriptStepId,
    string Block,
    JsonObject? Params,
    Dictionary<string, SlotElement> Slots,
    List<Layer>? Layers,
    SceneDuration Duration,
    Transition TransitionIn)
{
    public IEnumerable<string> ElementIds() =>
        Slots.Values.SelectMany(e => e.Items is null ? [e.Id] : e.Items.Select(i => i.Id).Prepend(e.Id))
            .Concat(Layers?.Select(l => l.Id) ?? []);
}

public sealed record SlotElement(string Id, string? Text, string? Asset, string? Icon, List<SlotElement>? Items);

public sealed record Layer(string Id, string Kind, double X, double Y, double Width, double Height, string? Text, string? Asset);

public sealed record SceneDuration(double Base, double Min, double Max);

public sealed record Transition(string Type, double? Duration, string? FromElementId, string? ToElementId);

public sealed record Targets(List<string> Platforms, List<string> Formats, List<int> Durations);
