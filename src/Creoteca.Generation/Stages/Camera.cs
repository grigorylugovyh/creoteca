using System.Text.Json;
using Creoteca.Render.Capture;
using Creoteca.Render.Dictionaries;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public static class Camera
{
    public const string Default = "push-in";

    public static List<PresetUse> Effects(SceneElement e, PlanElement laidOut, RenderTarget target, VocabularyEntry camera, double sceneEnd)
    {
        var zoom = camera.Params["zoom"].Default.GetDouble();
        var shift = camera.Params["shift"].Default.GetDouble();
        var depth = camera.Params["depth"].Default.GetDouble();
        var direction = camera.Params["direction"].Default.GetString()!;
        if (e.Effects is { Count: > 0 } own)
            return [.. own.Select(f => f.Preset switch
            {
                "kenBurns" => f with { Params = With(f.Params, "zoom", Math.Round(Math.Max(Math.Max(Number(f.Params, "zoom"), zoom), 1 + Number(f.Params, "shift") / 50), 3)) },
                "parallax" when e.Bleed == true => f with { Preset = "kenBurns", Params = KenBurns(zoom, shift, Text(f.Params, "direction") ?? direction) },
                "parallax" => f with { Params = With(f.Params, "depth", Math.Max(Number(f.Params, "depth"), depth)) },
                _ => f,
            })];
        if (e.Text is not null || e.AttachTo is not null)
            return [];
        if (e.Bleed == true)
            return [new("kenBurns", 0, sceneEnd, Params: KenBurns(zoom, shift, direction))];
        if (laidOut.Box is not { } box || box.W * box.H < HardRules.SmallPicture * target.Width * target.Height)
            return [];
        var from = e.Enter?.At ?? 0;
        return [camera.Params["near"].Default.GetString() == "grow"
            ? new("kenBurns", from, Math.Round(sceneEnd - from, 3), Params: KenBurns(Math.Round(1 + (zoom - 1) / 2, 3), 0, direction))
            : new("parallax", from, Math.Round(sceneEnd - from, 3), Params: JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["depth"] = depth, ["direction"] = direction }))];
    }

    static JsonElement KenBurns(double zoom, double shift, string direction) =>
        JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["zoom"] = zoom, ["shift"] = shift, ["direction"] = direction });

    static JsonElement With(JsonElement? parameters, string key, double value)
    {
        var all = parameters is { ValueKind: JsonValueKind.Object } p ? p.EnumerateObject().ToDictionary(x => x.Name, x => (object)x.Value.Clone()) : [];
        all[key] = value;
        return JsonSerializer.SerializeToElement(all);
    }

    static double Number(JsonElement? parameters, string name) =>
        parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    static string? Text(JsonElement? parameters, string name) =>
        parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
