using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public sealed record GraphicsReply(Dictionary<string, DrawnGraphic> Graphics);

public sealed partial class GraphicsStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Graphics";
    public const int MaxOutputTokens = 64_000;
    public const string StatesSheet = "graphics-states.png";
    static readonly string[] Broken = ["composition.error", "composition.history"];

    public async Task<StageResult<SceneDirection>> RunAsync(SceneDirection plan, RenderTarget target, string assetRoot, IReadOnlyDictionary<string, string> assets, string model, string? sourceRunId = null, PromptTemplate? prompt = null, string? reasoningEffort = "low")
    {
        prompt ??= prompts.Latest("graphics", "default");
        plan = Tempo.Apply(plan, Creoteca.Render.Dictionaries.Vocabularies.Default).Plan;
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["metaphor"] = plan.Metaphor,
                ["motif"] = plan.Motif,
                ["mood"] = plan.Mood,
                ["signature"] = plan.Signature,
                ["motion"] = plan.Motion,
                ["background"] = plan.Palette.Background,
                ["text"] = plan.Palette.Text,
                ["accent"] = plan.Palette.Accent,
                ["extra"] = plan.Palette.Extra is { Count: > 0 } extra ? string.Join(", ", extra) : "нет",
                ["graphics"] = Describe(plan),
                ["rules"] = HardRules.Text(GraphicsChecks.Rules),
                ["example"] = File.ReadAllText(Path.Combine(prompts.Root, "graphics", "example.json")),
            },
            model,
            new { sourceRun = sourceRunId, plan, target = new { target.Platform, target.Format, target.Duration } },
            prompts.Latest("shared", "fix"),
            Temperature: 0.7,
            JsonMode: true,
            MaxOutputTokens: MaxOutputTokens,
            ReasoningEffort: reasoningEffort);

        byte[]? sheet = null;
        return await runner.RunAsync(
            call,
            async (_, reply) =>
            {
                var parsed = JsonReply.Parse<GraphicsReply>(reply);
                if (parsed.Value?.Graphics is not { } drawn)
                    return new StageCheck<SceneDirection>(null, [parsed.Error ?? "Response must be {\"graphics\": {…}}"]);
                var check = GraphicsChecks.Check(plan, drawn);
                if (check.Errors.Count > 0)
                    return new StageCheck<SceneDirection>(plan, check.Errors, Notes: check.Notes);
                var applied = GraphicsChecks.Apply(plan, check.Graphics);
                var errors = await BreakageAsync(applied, target, assetRoot, assets);
                if (errors.Count == 0)
                    sheet = await StatesAsync(applied, assetRoot, target);
                return new StageCheck<SceneDirection>(applied, errors, Notes: check.Notes);
            },
            (run, result) =>
            {
                run.WriteFile("graphics.json", JsonSerializer.Serialize(result.Graphics, new JsonSerializerOptions(JsonReply.Options) { WriteIndented = true }));
                if (sheet is not null)
                    File.WriteAllBytes(Path.Combine(run.Directory, StatesSheet), sheet);
            });
    }

    public static string Describe(SceneDirection plan)
    {
        var text = new StringBuilder();
        foreach (var (name, graphic) in plan.Graphics)
        {
            text.AppendLine($"### {name} ({graphic.Role})");
            text.AppendLine($"Что это: {graphic.What}");
            text.AppendLine("Состояния:");
            foreach (var (state, description) in graphic.States)
                text.AppendLine($"- {state}: {description}");
            text.AppendLine("Где стоит:");
            foreach (var scene in plan.Scenes)
                foreach (var e in scene.Elements.Where(e => e.Graphic == name))
                {
                    var changes = (e.States ?? []).Select(c => $"на такте {c.Beat ?? 0} ({N(c.At)} с сцены) → {c.State} за {N(c.Duration)} с");
                    var place = SlotRule(scene.Layout, e.Id);
                    text.AppendLine($"- сцена {scene.Id} ({scene.Role}, {N(scene.Duration)} с, такты с {string.Join(", ", (scene.BeatTimes ?? [0]).Select(N))} с), элемент {e.Id}: {e.What}; зачем — {e.Purpose}; начинает в состоянии {e.State ?? graphic.States.Keys.First()}"
                        + (changes.Any() ? $"; {string.Join("; ", changes)}" : "")
                        + (place is null ? "" : $"; место в кадре: {place}")
                        + $"; кадр: {string.Join(" / ", scene.Steps.Select(s => s.Frame).Where(f => f is not null))}");
                }
            text.AppendLine();
        }
        return text.ToString().TrimEnd();
    }

    public static async Task<List<string>> BreakageAsync(SceneDirection plan, RenderTarget target, string assetRoot, IReadOnlyDictionary<string, string> assets)
    {
        target = target with { Duration = SceneChecks.Durations(plan).Max() };
        var compiled = await SceneCompiler.CompileAsync(plan, target, assetRoot, assets);
        await using var session = await PlayerSession.OpenCompositionAsync(compiled.Composition, assetRoot, target);
        var errors = await CompositionLinter.LintAsync(session, compiled.Composition);
        return [.. errors.Where(e => Broken.Contains(e.Code)).Select(e => $"{e.Path}: {e.Message}; the graphic values or code break the video, fix them")];
    }

    public static async Task<byte[]> StatesAsync(SceneDirection plan, string assetRoot, RenderTarget target)
    {
        var cells = plan.Graphics.SelectMany(g => g.Value.States.Keys.Select(s => (Graphic: g.Key, State: s, Spec: g.Value))).ToList();
        var columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(cells.Count)));
        var size = target.Width / columns;
        var html = new StringBuilder();
        var js = new StringBuilder("Creative.timeline((tl) => {\n");
        for (var i = 0; i < cells.Count; i++)
        {
            var (graphic, state, spec) = cells[i];
            var id = $"{graphic}-{state}";
            html.Append($"<div class=\"cell\" style=\"left:{i % columns * size}px;top:{i / columns * size}px;width:{size}px;height:{size}px\"><div class=\"art\" data-cell=\"{id}\">{spec.Svg}</div><div class=\"label\">{graphic} · {state}</div></div>");
            foreach (var part in spec.Values?.GetProperty(state).EnumerateObject() ?? Enumerable.Empty<JsonProperty>())
            {
                var props = part.Value.EnumerateObject().Select(p => p.Name == "morph" ? $"morphSVG: {p.Value.GetRawText()}" : $"{JsonSerializer.Serialize(p.Name)}: {p.Value.GetRawText()}");
                js.Append($"  tl.set(document.querySelectorAll('[data-cell=\"{id}\"] [data-part=\"{part.Name}\"]'), {{ transformOrigin: '50% 50%', {string.Join(", ", props)} }}, 0);\n");
            }
        }
        js.Append("});");
        var css = $".cell {{ position: absolute; box-sizing: border-box; border: 1px solid rgba(255,255,255,.15); }} .art {{ position: absolute; inset: 8% 8% 16% 8%; }} .art > svg {{ width: 100%; height: 100%; display: block; }} .label {{ position: absolute; left: 0; right: 0; bottom: 3%; text-align: center; font: 600 {Math.Max(16, size / 14)}px Inter, sans-serif; color: {plan.Palette.Text}; }} #stage {{ background: {plan.Palette.Background}; }}";
        var composition = new Composition(target.Format, target.Duration, html.ToString(), css, js.ToString());
        await using var session = await PlayerSession.OpenCompositionAsync(composition, assetRoot, target);
        return await session.CaptureAsync(0);
    }

    static string? SlotRule(string layout, string id) =>
        Regex.Matches(layout, $$"""\[data-slot="{{Regex.Escape(id)}}"\]\s*\{([^}]*)\}""").Select(m => m.Groups[1].Value.Trim()).LastOrDefault();

    static string N(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);
}
