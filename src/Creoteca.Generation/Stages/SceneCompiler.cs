using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Render.Capture;
using Creoteca.Render.Dictionaries;
using Creoteca.Render.Model;

namespace Creoteca.Generation.Stages;

public sealed record CompiledScenes(Composition Composition, List<string> Errors, List<string> Notes, List<PlanElement> Elements);

public sealed record SceneProject(SceneDirection Plan, Dictionary<string, string> Assets)
{
    public const string FileName = "scenes.json";

    public void Save(string project) =>
        File.WriteAllText(Path.Combine(project, FileName), JsonSerializer.Serialize(this, Llm.PromptJson.Options));

    public static SceneProject Load(string path) => Llm.JsonReply.Parse<SceneProject>(File.ReadAllText(path)).Value!;
}

public static partial class SceneCompiler
{
    const string BaseCss = """
        #stage { container: frame / size; }
        .scene { position: absolute; inset: 0; display: none; overflow: hidden; }
        .scene .el { position: absolute !important; inset: 0 !important; width: auto !important; height: auto !important; min-width: 0 !important; min-height: 0 !important; max-width: none !important; max-height: none !important; aspect-ratio: auto !important; margin: 0 !important; }
        .scene .el > img { display: block; width: 100%; height: 100%; object-fit: cover; }
        .scene .el > svg { display: block; width: 100%; height: 100%; overflow: visible; }
        """;

    const string Helpers = """
          const graphic = (id, values, state, at, changes) => {
            const svg = document.querySelector(`[data-id="${id}"] svg`);
            const apply = (name, time, duration) => {
              for (const [part, props] of Object.entries(values[name] || {})) {
                const parts = svg.querySelectorAll(`[data-part="${part}"]`);
                if (!parts.length) throw new Error(`graphic #${id}: state ${name} names part ${part}, which is not in its svg`);
                const { morph, ...rest } = props;
                const to = { transformOrigin: '50% 50%', ...rest, ...(morph ? { morphSVG: morph } : {}) };
                if (duration > 0) tl.to(parts, { ...to, duration, ease: 'power2.inOut' }, time);
                else tl.set(parts, to, time);
              }
            };
            apply(state, 0, 0);
            for (const [time, name, duration] of changes) apply(name, time, duration);
          };

        """;

    public static async Task<CompiledScenes> CompileAsync(SceneDirection plan, RenderTarget target, string assetRoot, IReadOnlyDictionary<string, string> assets, Vocabularies? vocabularies = null)
    {
        vocabularies ??= Vocabularies.Default;
        var notes = new List<string>();
        var scenes = Separate(SceneChecks.Scenes(plan, target.Duration).ToList(), vocabularies, notes);
        await using var session = await PlayerSession.OpenCompositionAsync(new Composition(target.Format, target.Duration, "", "", "Creative.timeline(() => {});"), assetRoot, target);
        var html = new StringBuilder();
        var css = new StringBuilder(BaseCss).Append($"#stage, .scene {{ background-color: {plan.Palette.Background}; color: {plan.Palette.Text}; }}\n");
        var js = new StringBuilder("Creative.timeline((tl, ctx) => {\n").Append(Helpers);
        var errors = new List<string>();
        var laidOut = new List<PlanElement>();
        var starts = new List<double>();
        var start = 0.0;
        foreach (var scene in scenes)
        {
            starts.Add(start);
            var path = $"/scenes/{plan.Scenes.FindIndex(s => s.Id == scene.Id)}";
            var sceneTarget = target with { Duration = (int)Math.Ceiling(scene.Duration) };
            var direction = AsDirection(plan, scene, vocabularies);
            var (placed, layoutErrors, _) = await AdaptivePlan.PlaceAsync(session, direction, sceneTarget, Canvas(plan, scene, target));
            var elements = PlanGeometry.Repair(placed.Elements!, sceneTarget, notes);
            errors.AddRange(layoutErrors.Concat(PlanGeometry.Check(elements, sceneTarget, sceneTarget.Duration)).Select(e => $"{path}: {e}"));
            laidOut.AddRange(elements);
            var final = direction with { Elements = elements };

            html.Append($"<div class=\"scene\" data-scene=\"{Encode(scene.Id)}\">");
            foreach (var e in scene.Elements)
                html.Append(Element(e, plan, assets));
            html.Append("</div>");
            css.Append(PlanLayout.Css(final)).Append(Restyle(scene.Layout)).Append('\n');
            Timeline(js, scene, elements, plan, start, vocabularies);
            start += scene.Duration;
        }
        Visibility(js, scenes, starts, vocabularies);
        js.Append("});\n");
        return new(new Composition(target.Format, target.Duration, html.ToString(), css.ToString(), js.ToString()), errors, notes, laidOut);
    }

    public static double[] Times(SceneDirection plan, RenderTarget target, Vocabularies? vocabularies = null)
    {
        vocabularies ??= Vocabularies.Default;
        var scenes = SceneChecks.Scenes(plan, target.Duration).ToList();
        var halves = scenes.Select((s, i) => i > 0 && s.TransitionIn is { } t ? Duration(t, vocabularies.Transitions) / 2 : 0).ToList();
        var times = new List<double>();
        var start = 0.0;
        for (var i = 0; i < scenes.Count; i++)
        {
            var end = start + scenes[i].Duration;
            if (halves[i] > 0)
                times.Add(start);
            times.Add(Math.Min(start + halves[i] + 0.4, start + scenes[i].Duration / 2));
            times.Add(start + scenes[i].Duration / 2);
            times.Add(i + 1 < scenes.Count ? end - halves[i + 1] - 0.1 : target.Duration - 1.0 / target.Fps);
            start = end;
        }
        var last = Math.Floor((target.Duration - 1.0 / target.Fps) * 10) / 10;
        return [.. times.Select(t => Math.Min(Math.Round(Math.Max(t, 0), 1, MidpointRounding.AwayFromZero), last)).Distinct().Order()];
    }

    public static async Task<byte[]> SheetAsync(SceneDirection plan, RenderTarget target, string assetRoot, IReadOnlyDictionary<string, string> assets)
    {
        var compiled = await CompileAsync(plan, target, assetRoot, assets);
        await using var session = await PlayerSession.OpenCompositionAsync(compiled.Composition, assetRoot, target);
        return await session.ContactSheetAsync(Times(plan, target), columns: 4, cellWidth: target.Width >= target.Height ? 360 : 270);
    }

    const double TextFade = 0.3;

    static List<DirectedScene> Separate(List<DirectedScene> scenes, Vocabularies vocabularies, List<string> notes)
    {
        var result = scenes.ToList();
        for (var i = 1; i < result.Count; i++)
        {
            var half = (result[i].TransitionIn is { } t ? Duration(t, vocabularies.Transitions) : 0) / 2;
            if (half <= 0)
                continue;
            var before = result[i - 1];
            var leave = before.Duration - half - TextFade;
            result[i - 1] = before with
            {
                Elements = [.. before.Elements.Select(e => e.Text is null || e.Exit is { } x && x.At + Duration(x, vocabularies.Enter) <= before.Duration - half ? e : Note(e with { Exit = new PresetUse("fade", Math.Max(leave, (e.Enter?.At ?? 0) + 0.1), TextFade) }, notes, $"#{e.Id} fades out by {N(before.Duration - half)} s of its scene, before the transition into {result[i].Id}"))],
            };
            var after = result[i];
            result[i] = after with
            {
                Elements = [.. after.Elements.Select(e => e.Text is null || e.Enter is { } n && n.At >= half ? e : Note(e with { Enter = e.Enter is { } enter ? enter with { At = half } : new PresetUse("fade", half, TextFade) }, notes, $"#{e.Id} enters at {N(half)} s of its scene, after the transition from {before.Id}"))],
            };
        }
        return result;
    }

    static SceneElement Note(SceneElement e, List<string> notes, string note)
    {
        notes.Add(note);
        return e;
    }

    static CreativeDirection AsDirection(SceneDirection plan, DirectedScene scene, Vocabularies vocabularies) => new(
        plan.Metaphor, plan.Motif, plan.Mood, plan.Palette, plan.Fonts, plan.Motion, plan.Signature, plan.Devices,
        [.. scene.Steps.Select(s => new StoryboardFrame(s.StepId, s.Frame ?? "", "", s.Start, s.End))],
        Structure: plan.Structure,
        Elements: [.. scene.Elements.Select(e => new PlanElement(
            e.Id, e.What, e.Purpose, null,
            e.Enter is { } enter ? new PlanMove(enter.At, enter.Preset, Duration(enter, vocabularies.Enter)) : new PlanMove(0, "stands", 0),
            e.Exit is { } exit ? new PlanMove(exit.At, exit.Preset, Duration(exit, vocabularies.Enter)) : null,
            Text: e.Text, Role: e.Role, Font: e.Font, MaxLines: e.MaxLines, Layer: e.Layer, Bleed: e.Bleed, AttachTo: e.AttachTo, MaxWidth: e.MaxWidth))],
        Layout: scene.Layout);

    public const double HeroSide = 0.45;
    public const double TallHeroSide = 0.6;

    public static double MinHeroSide(RenderTarget target) =>
        Math.Min(target.Width, target.Height) * (target.Width < target.Height * 0.9 ? TallHeroSide : HeroSide);

    static Dictionary<string, double?>? Canvas(SceneDirection plan, DirectedScene scene, RenderTarget target) =>
        !scene.Layout.Contains(".canvas") ? null
            : scene.Elements.Where(e => e.Text is null && e.Bleed != true && e.AttachTo is null)
                .ToDictionary(e => e.Id, e => e.Graphic is { } g && plan.Graphics.TryGetValue(g, out var spec) && spec.Role == "hero" ? MinHeroSide(target) : (double?)null);

    static double Duration(PresetUse use, Vocabulary vocabulary) => use.Duration ?? vocabulary.Find(use.Preset)?.Duration ?? 0;

    static string Element(SceneElement e, SceneDirection plan, IReadOnlyDictionary<string, string> assets)
    {
        var role = e.Role is { } r ? $" data-role=\"{Encode(r)}\"" : "";
        var content = e.Text is { } text ? Encode(text)
            : e.Asset is { } asset ? $"<img src=\"{Encode(assets.TryGetValue(asset, out var file) ? file : $"assets/{asset}")}\" alt=\"\">"
            : e.Graphic is { } name && plan.Graphics.TryGetValue(name, out var graphic) ? Scoped(graphic.Svg ?? "", e.Id)
            : "";
        return $"<div data-id=\"{Encode(e.Id)}\"{role}><div class=\"el\">{content}</div></div>";
    }

    static string Scoped(string svg, string prefix)
    {
        var ids = SvgId().Matches(svg).Select(m => m.Groups[1].Value).ToHashSet();
        return ids.Count == 0 ? svg : SvgReference().Replace(svg, m => ids.Contains(m.Groups[2].Value) ? $"{m.Groups[1].Value}{prefix}-{m.Groups[2].Value}" : m.Value);
    }

    static string Restyle(string layout) =>
        Slot().Replace(layout, m => m.Groups[1].Success ? $"[data-id=\"{m.Groups[1].Value}\"] > .el" : "[data-id] > .el");

    static void Timeline(StringBuilder js, DirectedScene scene, List<PlanElement> elements, SceneDirection plan, double start, Vocabularies vocabularies)
    {
        var sceneSelector = $"[data-scene=\"{scene.Id}\"]";
        foreach (var effect in scene.Effects ?? [])
            js.Append($"  ctx.effect({S(sceneSelector)}, {S(effect.Preset)}, {Options(effect, start, vocabularies.Effects)});\n");
        foreach (var e in scene.Elements)
        {
            var body = $"[data-id=\"{e.Id}\"] > .el";
            var repaired = elements.First(p => p.Id == e.Id);
            if (e.Enter is { } enter)
                js.Append($"  ctx.enter({S(body)}, {S(enter.Preset)}, {Options(enter with { At = repaired.Enter.At }, start, vocabularies.Enter)});\n");
            if (e.Exit is { } exit)
                js.Append($"  ctx.exit({S(body)}, {S(exit.Preset)}, {Options(exit with { At = repaired.Exit?.At ?? exit.At }, start, vocabularies.Enter)});\n");
            foreach (var effect in e.Effects ?? [])
                js.Append($"  ctx.effect({S(body)}, {S(effect.Preset)}, {Options(effect, start, vocabularies.Effects)});\n");
            Moves(js, e.Id, repaired, start);
            if (e.Graphic is { } name && plan.Graphics.TryGetValue(name, out var graphic))
            {
                if (graphic.Values is { } values)
                {
                    var changes = string.Join(", ", (e.States ?? []).Select(c => $"[{N(start + c.At)}, {S(c.State)}, {N(c.Duration)}]"));
                    js.Append($"  graphic({S(e.Id)}, {values.GetRawText()}, {S(e.State ?? graphic.States.Keys.First())}, {N(start)}, [{changes}]);\n");
                }
                if (graphic.Code is { } code)
                    js.Append($"  {{ const sub = gsap.timeline(); ((svg, tl, ctx) => {{\n{code}\n  }})(document.querySelector({S($"[data-id=\"{e.Id}\"] svg")}), sub, ctx); tl.add(sub, {N(start)}); }}\n");
            }
        }
    }

    static void Moves(StringBuilder js, string id, PlanElement e, double start)
    {
        if (e.Box is not { } first)
            return;
        var outer = S($"[data-id=\"{id}\"]");
        foreach (var change in (e.Changes ?? []).Where(c => c.Box is not null))
        {
            var box = change.Box!;
            var to = $"x: {N(box.X - first.X)}, y: {N(box.Y - first.Y)}, scaleX: {N(first.W > 0 ? box.W / first.W : 1)}, scaleY: {N(first.H > 0 ? box.H / first.H : 1)}, transformOrigin: '0 0'";
            var duration = change.Duration ?? AdaptivePlan.MoveSeconds;
            var at = start + change.At;
            if (change.Fade == true)
                js.Append($"  tl.to({outer}, {{ opacity: 0, duration: {N(duration / 2)}, ease: 'sine.in' }}, {N(at)}).set({outer}, {{ {to} }}, {N(at + duration / 2)}).to({outer}, {{ opacity: 1, duration: {N(duration / 2)}, ease: 'sine.out' }}, {N(at + duration / 2)});\n");
            else
                js.Append($"  tl.to({outer}, {{ {to}, duration: {N(duration)}, ease: 'power2.inOut' }}, {N(at)});\n");
        }
    }

    static void Visibility(StringBuilder js, List<DirectedScene> scenes, List<double> starts, Vocabularies vocabularies)
    {
        var windows = scenes.Select(s => s.TransitionIn is { } t ? Duration(t, vocabularies.Transitions) : 0).ToList();
        for (var i = 0; i < scenes.Count; i++)
        {
            var selector = S($"[data-scene=\"{scenes[i].Id}\"]");
            var from = Math.Max(0, starts[i] - windows[i] / 2);
            js.Append($"  tl.set({selector}, {{ display: 'block' }}, {N(from)});\n");
            if (i + 1 < scenes.Count)
                js.Append($"  tl.set({selector}, {{ display: 'none' }}, {N(starts[i + 1] + windows[i + 1] / 2)});\n");
            if (i > 0 && scenes[i].TransitionIn is { } transition)
                js.Append($"  ctx.transition({S($"[data-scene=\"{scenes[i - 1].Id}\"]")}, {selector}, {S(transition.Preset)}, {Options(transition with { At = starts[i] - windows[i] / 2 }, 0, vocabularies.Transitions)});\n");
        }
    }

    static string Options(PresetUse use, double start, Vocabulary vocabulary)
    {
        var parts = new List<string> { $"at: {N(start + use.At)}", $"duration: {N(Duration(use, vocabulary))}" };
        if (use.Ease is { } ease)
            parts.Add($"ease: {S(ease)}");
        if (use.Params is { ValueKind: JsonValueKind.Object } parameters)
            parts.Add($"params: {parameters.GetRawText()}");
        return $"{{ {string.Join(", ", parts)} }}";
    }

    static string S(string value) => JsonSerializer.Serialize(value);

    static string N(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    static string Encode(string text) => WebUtility.HtmlEncode(text);

    [GeneratedRegex("""\[data-slot(?:\s*=\s*["']?([^"'\]]+)["']?)?\]""")]
    private static partial Regex Slot();

    [GeneratedRegex("\\bid=\"([^\"]+)\"")]
    private static partial Regex SvgId();

    [GeneratedRegex("""(\bid="|url\(#|href="#)([A-Za-z0-9_\-]+)""")]
    private static partial Regex SvgReference();
}
