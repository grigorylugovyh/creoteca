using System.Text.Json;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Render.Validation;

public static class LayoutValidator
{
    const double Tolerance = 1;

    public static async Task<IReadOnlyList<ValidationError>> ValidateAsync(PlayerSession session, string documentJson)
    {
        var paths = ElementPaths(SceneDocument.Parse(documentJson));
        var t = session.Target;
        var left = t.SafeInsets.Left * t.Width;
        var top = t.SafeInsets.Top * t.Height;
        var right = t.Width - t.SafeInsets.Right * t.Width;
        var bottom = t.Height - t.SafeInsets.Bottom * t.Height;

        var errors = new List<ValidationError>();
        var boxes = await session.EvaluateAsync<JsonElement>("() => window.__creoteca.layout()");
        foreach (var box in boxes.EnumerateArray())
        {
            var id = box.GetProperty("elementId").GetString()!;
            var x = box.GetProperty("x").GetDouble();
            var y = box.GetProperty("y").GetDouble();
            var width = box.GetProperty("width").GetDouble();
            var height = box.GetProperty("height").GetDouble();
            if (x >= left - Tolerance && y >= top - Tolerance && x + width <= right + Tolerance && y + height <= bottom + Tolerance)
                continue;
            errors.Add(new(paths.GetValueOrDefault(id, $"#{id}"), "safeZone.violation",
                $"{t.Platform} {t.Format}: element '{id}' at {x:0},{y:0} size {width:0}x{height:0} leaves the safe area {left:0},{top:0}-{right:0},{bottom:0}"));
        }
        return errors;
    }

    static Dictionary<string, string> ElementPaths(SceneDocument doc)
    {
        var paths = new Dictionary<string, string>();
        for (var i = 0; i < doc.Scenes.Count; i++)
        {
            var scene = doc.Scenes[i];
            foreach (var (name, element) in scene.Slots)
            {
                paths[element.Id] = $"/scenes/{i}/slots/{name}";
                for (var k = 0; k < (element.Items?.Count ?? 0); k++)
                    paths[element.Items![k].Id] = $"/scenes/{i}/slots/{name}/items/{k}";
            }
            for (var j = 0; j < (scene.Layers?.Count ?? 0); j++)
                paths[scene.Layers![j].Id] = $"/scenes/{i}/layers/{j}";
        }
        return paths;
    }
}
