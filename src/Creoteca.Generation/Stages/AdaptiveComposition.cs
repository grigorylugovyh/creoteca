using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Generation.Stages;

public sealed record AdaptiveSource(CreativeDirection Direction, string Css);

public static class AdaptiveComposition
{
    public const string FileName = "adaptive.json";

    public static void Save(string project, CreativeDirection direction, string css) =>
        File.WriteAllText(Path.Combine(project, FileName), JsonSerializer.Serialize(new AdaptiveSource(direction, css), PromptJson.Options));

    public static bool Exists(string project) => File.Exists(Path.Combine(project, FileName));

    public static AdaptiveSource Load(string project) => JsonReply.Parse<AdaptiveSource>(File.ReadAllText(Path.Combine(project, FileName))).Value!;

    public static async Task<(Composition Composition, List<string> Errors)> ForFormatAsync(string project, RenderTarget target)
    {
        var source = Load(project);
        var composition = Composition.Parse(File.ReadAllText(Path.Combine(project, "composition.json")));
        var frame = await AdaptivePlan.SolveAsync(source.Direction, target, project);
        var errors = PlanGeometry.Check(frame.Placed.Elements!, target, target.Duration).Select(e => $"[{target.Format}] {e}").ToList();
        return (composition with { Format = target.Format, Css = $"{source.Css}\n{PlanLayout.Css(frame.Placed)}", Geometry = frame.Geometry }, errors);
    }
}
