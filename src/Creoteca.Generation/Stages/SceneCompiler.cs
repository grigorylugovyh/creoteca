using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Render.Capture;
using Creoteca.Render.Dictionaries;
using Creoteca.Render.Model;

namespace Creoteca.Generation.Stages;

public sealed record CompiledScenes(Composition Composition, List<string> Errors, List<string> Notes, List<PlanElement> Elements, List<string> Collisions);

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

    public const int RepairPasses = 2;

    public static async Task<CompiledScenes> CompileAsync(SceneDirection plan, RenderTarget target, string assetRoot, IReadOnlyDictionary<string, string> assets, Vocabularies? vocabularies = null)
    {
        vocabularies ??= Vocabularies.Default;
        if (plan.Only15 == true && target.Duration > SceneChecks.ShortSeconds)
            throw new InvalidOperationException($"the video is made for {SceneChecks.ShortSeconds} s only: the site gives nothing for a {target.Duration} s version");
        var flow = new HashSet<string>();
        var plated = new HashSet<string>();
        var fixes = new List<string>();
        var paths = plan.Scenes.SelectMany((s, i) => s.Elements.Select(e => (e.Id, Path: $"/scenes/{i}", Scene: s.Id, Element: e))).ToDictionary(e => e.Id);
        for (var pass = 0; ; pass++)
        {
            var built = await BuildAsync(plan, target, assetRoot, assets, vocabularies, flow);
            List<Collision> collisions;
            await using (var session = await PlayerSession.OpenCompositionAsync(built.Compiled.Composition, assetRoot, target))
                collisions = await SceneCollisions.FindAsync(session, plan, target);
            var same = collisions.Where(c => c.Picture && paths.TryGetValue(c.Text, out var t) && paths.TryGetValue(c.Other, out var o) && t.Scene == o.Scene).ToList();
            var plates = same.Where(c => paths[c.Other].Element.Graphic is not null && !plated.Contains(c.Text)).DistinctBy(c => c.Text).ToList();
            var moves = same.Where(c => paths[c.Other].Element.Asset is not null && built.Canvas.Contains(c.Other)).DistinctBy(c => c.Other).ToList();
            if (pass == RepairPasses || plates.Count + moves.Count == 0)
            {
                var notes = built.Compiled.Notes.Concat(fixes).ToList();
                var composition = await Legibility.RepairAsync(built.Compiled.Composition, target, assetRoot, plan.Palette, notes);
                return built.Compiled with { Composition = composition, Notes = notes, Collisions = [.. collisions.Select(c => Describe(c, paths.TryGetValue(c.Text, out var t) ? t.Path : ""))] };
            }
            foreach (var move in moves)
            {
                flow.Add(move.Other);
                fixes.Add($"{paths[move.Other].Path}: #{move.Other} is a picture of the picture layer over #{move.Text}, the code puts it in the text flow");
            }
            foreach (var plate in plates)
            {
                plated.Add(plate.Text);
                fixes.Add($"{paths[plate.Text].Path}: #{plate.Text} lies on graphic #{plate.Other}: the code puts it on an opaque plate above the graphic");
            }
            plan = Plate(plan, [.. plates.Select(c => (paths[c.Text].Scene, c.Text, c.Other))]);
        }
    }

    static string Describe(Collision c, string path) => c.Picture
        ? $"{path}: #{c.Text} lies on #{c.Other} from {N(c.From)} s; move them apart in the layout, or, if the text reads well there, put it on the picture on purpose with on: \"{c.Other}\""
        : $"{path}: #{c.Text} overlaps #{c.Other} from {N(c.From)} s; move one of them or let the first one leave before the second one enters";

    static async Task<(CompiledScenes Compiled, HashSet<string> Canvas)> BuildAsync(SceneDirection plan, RenderTarget target, string assetRoot, IReadOnlyDictionary<string, string> assets, Vocabularies vocabularies, HashSet<string> flow)
    {
        plan = Whole(plan, assetRoot, assets);
        var timed = Tempo.Apply(plan, vocabularies);
        plan = timed.Plan;
        var notes = timed.Notes.ToList();
        var scenes = SceneChecks.Scenes(plan, target.Duration).ToList();
        await using var session = await PlayerSession.OpenCompositionAsync(new Composition(target.Format, target.Duration, "", "", "Creative.timeline(() => {});"), assetRoot, target);
        var html = new StringBuilder();
        var css = new StringBuilder(BaseCss).Append($"#stage, .scene {{ background-color: {plan.Palette.Background}; color: {plan.Palette.Text}; }}\n");
        var js = new StringBuilder("Creative.timeline((tl, ctx) => {\n").Append(Helpers);
        var errors = timed.Errors.ToList();
        var laidOut = new List<PlanElement>();
        var starts = new List<double>();
        var start = 0.0;
        var pictures = new HashSet<string>();
        var windows = Windows(scenes, vocabularies);
        var camera = vocabularies.Axes["camera"].Find(plan.Camera) ?? vocabularies.Axes["camera"].Find(Camera.Default)!;
        foreach (var (scene, i) in scenes.Select((s, i) => (s, i)))
        {
            starts.Add(start);
            var path = $"/scenes/{plan.Scenes.FindIndex(s => s.Id == scene.Id)}";
            var sceneTarget = target with { Duration = (int)Math.Ceiling(scene.Duration) };
            var direction = AsDirection(plan, scene, vocabularies);
            var canvas = Canvas(plan, scene, target);
            foreach (var id in flow)
                canvas?.Remove(id);
            var (placed, layoutErrors, _) = await AdaptivePlan.PlaceAsync(session, direction, sceneTarget, canvas);
            var repairs = new List<string>();
            var elements = PlanGeometry.Repair(placed.Elements!, sceneTarget, repairs);
            if (canvas is not null && PlanGeometry.OutsideFrame(elements, sceneTarget).Where(canvas.ContainsKey).ToList() is { Count: > 0 } moved)
            {
                foreach (var id in moved)
                {
                    canvas.Remove(id);
                    notes.Add($"{path}: #{id} is a picture of the picture layer the layout puts outside the frame, the code puts it in the text flow");
                }
                (placed, layoutErrors, _) = await AdaptivePlan.PlaceAsync(session, direction, sceneTarget, canvas);
                repairs.Clear();
                elements = PlanGeometry.Repair(placed.Elements!, sceneTarget, repairs);
            }
            notes.AddRange(repairs);
            errors.AddRange(layoutErrors.Concat(PlanGeometry.Check(elements, sceneTarget, sceneTarget.Duration)).Select(e => $"{path}: {e}"));
            if (canvas is not null)
                pictures.UnionWith(canvas.Keys);
            laidOut.AddRange(elements);
            var final = direction with { Elements = elements };

            html.Append($"<div class=\"scene\" data-scene=\"{Encode(scene.Id)}\">");
            foreach (var e in scene.Elements)
                html.Append(Element(e, plan, assets));
            html.Append("</div>");
            css.Append(PlanLayout.Css(final)).Append(Restyle(Brighter(scene.Layout, [.. scene.Elements.Where(e => e.Asset is not null).Select(e => e.Id)]), scene.Id)).Append('\n');
            Timeline(js, scene, elements, plan, start, vocabularies, target, camera, windows[i] / 2, i + 1 < scenes.Count ? windows[i + 1] / 2 : 0);
            start += scene.Duration;
        }
        Visibility(js, scenes, starts, vocabularies);
        js.Append("});\n");
        return (new(new Composition(target.Format, target.Duration, html.ToString(), css.ToString(), js.ToString()), errors, notes, laidOut, []), pictures);
    }

    public static double[] Times(SceneDirection plan, RenderTarget target, Vocabularies? vocabularies = null)
    {
        vocabularies ??= Vocabularies.Default;
        var scenes = SceneChecks.Scenes(Tempo.Apply(plan, vocabularies).Plan, target.Duration).ToList();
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

    static CreativeDirection AsDirection(SceneDirection plan, DirectedScene scene, Vocabularies vocabularies) => new(
        plan.Metaphor, plan.Motif, plan.Mood, plan.Palette, plan.Fonts, plan.Motion, plan.Signature, plan.Devices,
        [.. scene.Steps.Select(s => new StoryboardFrame(s.StepId, s.Frame ?? "", "", s.Start, s.End))],
        Structure: plan.Structure,
        Elements: [.. scene.Elements.Select(e => new PlanElement(
            e.Id, e.What, e.Purpose, null,
            e.Enter is { } enter ? new PlanMove(enter.At, enter.Preset, Duration(enter, vocabularies.Enter)) : new PlanMove(0, "stands", 0),
            e.Exit is { } exit ? new PlanMove(exit.At, exit.Preset, Duration(exit, vocabularies.Enter)) : null,
            Text: e.Text is { } said ? Unbroken(said) : null, Role: e.Role, Font: e.Font, MaxLines: e.MaxLines, Layer: e.Layer, Bleed: e.Bleed, AttachTo: e.AttachTo, MaxWidth: e.MaxWidth, Ratio: e.Ratio))],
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
        var content = e.Text is { } text ? Encode(Unbroken(text))
            : e.Asset is { } asset ? $"<img src=\"{Encode(assets.TryGetValue(asset, out var file) ? file : $"assets/{asset}")}\" alt=\"\"{(e.Ratio is null ? "" : " style=\"object-fit: contain\"")}>"
            : e.Graphic is { } name && plan.Graphics.TryGetValue(name, out var graphic) ? Covering(Scoped(graphic.Svg ?? "", e.Id), e.Bleed == true)
            : "";
        return $"<div data-id=\"{Encode(e.Id)}\"{role}><div class=\"el\">{content}</div></div>";
    }

    static SceneDirection Whole(SceneDirection plan, string assetRoot, IReadOnlyDictionary<string, string> assets) => plan with
    {
        Scenes = [.. plan.Scenes.Select(s => s with { Elements = [.. s.Elements.Select(e => e is { Ratio: null, Asset: { } asset, Bleed: not true } && assets.TryGetValue(asset, out var file) && file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(assetRoot, file)) && Ingest.SiteCapture.SvgSize(File.ReadAllText(Path.Combine(assetRoot, file))) is { } size ? e with { Ratio = (double)size.Width / size.Height } : e)] })],
    };

    static string Covering(string svg, bool bleed)
    {
        var at = svg.IndexOf("<svg", StringComparison.Ordinal);
        return bleed && at >= 0 ? svg.Insert(at + 4, " preserveAspectRatio=\"xMidYMid slice\"") : svg;
    }

    static string Scoped(string svg, string prefix)
    {
        var ids = SvgId().Matches(svg).Select(m => m.Groups[1].Value).ToHashSet();
        return ids.Count == 0 ? svg : SvgReference().Replace(svg, m => ids.Contains(m.Groups[2].Value) ? $"{m.Groups[1].Value}{prefix}-{m.Groups[2].Value}" : m.Value);
    }

    static SceneDirection Plate(SceneDirection plan, List<(string Scene, string Text, string Graphic)> overs) => plan with
    {
        Scenes = [.. plan.Scenes.Select(scene => overs.Where(o => o.Scene == scene.Id).ToList() is { Count: > 0 } here
            ? scene with
            {
                Layout = scene.Layout + string.Concat(here.Select(o => $" [data-slot=\"{o.Text}\"] {{ background: {plan.Palette.Background}; padding: 0.15em 0.4em; width: fit-content; }}")),
                Elements = [.. scene.Elements.Select(e => here.FirstOrDefault(o => o.Text == e.Id) is { Text: not null } o
                    ? e with { Layer = Math.Max(e.Layer ?? 0, (scene.Elements.First(g => g.Id == o.Graphic).Layer ?? 0) + 1) }
                    : e)],
            }
            : scene)],
    };

    public static string Unbroken(string text) =>
        Whole().Replace(text, m => m.Value.Replace(" ", " ").Replace("-", "-⁠").Replace("/", "/⁠"));

    public const double PhotoBrightness = 0.8;

    static string Brighter(string layout, HashSet<string> photos) =>
        Rule().Replace(layout, rule => Slot().Matches(rule.Groups[1].Value).Any(m => photos.Contains(m.Groups[1].Value))
            ? rule.Groups[1].Value + Dimming().Replace(rule.Groups[2].Value, m => $"{m.Groups[1].Value}{N(Math.Max(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), PhotoBrightness))}")
            : rule.Value);

    static string Restyle(string layout, string scene) =>
        Slot().Replace(layout, m => $"[data-scene=\"{scene}\"] " + (m.Groups[1].Success ? $"[data-id=\"{m.Groups[1].Value}\"] > .el" : "[data-id] > .el"));

    static List<double> Windows(List<DirectedScene> scenes, Vocabularies vocabularies) =>
        [.. scenes.Select(s => s.TransitionIn is { } t ? Duration(t, vocabularies.Transitions) : 0)];

    static void Timeline(StringBuilder js, DirectedScene scene, List<PlanElement> elements, SceneDirection plan, double start, Vocabularies vocabularies, RenderTarget target, VocabularyEntry camera, double lead, double tail)
    {
        PresetUse Shown(PresetUse effect) => effect.At > 0
            ? effect with { Duration = Duration(effect, vocabularies.Effects) + tail }
            : effect with { At = effect.At - lead, Duration = Duration(effect, vocabularies.Effects) + lead + tail };
        var sceneSelector = $"[data-scene=\"{scene.Id}\"]";
        foreach (var effect in scene.Effects ?? [])
            js.Append($"  ctx.effect({S(sceneSelector)}, {S(effect.Preset)}, {Options(Shown(effect), start, vocabularies.Effects)});\n");
        foreach (var e in scene.Elements)
        {
            var body = $"[data-id=\"{e.Id}\"] > .el";
            var repaired = elements.First(p => p.Id == e.Id);
            if (e.Enter is { } enter)
                js.Append($"  ctx.enter({S(body)}, {S(enter.Preset)}, {Options(enter with { At = repaired.Enter.At }, start, vocabularies.Enter)});\n");
            if (e.Exit is { } exit)
                js.Append($"  ctx.exit({S(body)}, {S(exit.Preset)}, {Options(exit with { At = repaired.Exit?.At ?? exit.At }, start, vocabularies.Enter)});\n");
            foreach (var effect in Camera.Effects(e, repaired, target, camera, scene.Duration))
                js.Append($"  ctx.effect({S(body)}, {S(effect.Preset)}, {Options(Shown(effect), start, vocabularies.Effects)});\n");
            Moves(js, e.Id, repaired, start);
            if (e.Graphic is { } name && plan.Graphics.TryGetValue(name, out var graphic))
            {
                if (graphic.Values is { } values)
                {
                    var changes = string.Join(", ", (e.States ?? []).Select(c => $"[{N(start + c.At)}, {S(c.State)}, {N(c.Duration)}]"));
                    js.Append($"  graphic({S(e.Id)}, {values.GetRawText()}, {S(e.State ?? graphic.States.Keys.First())}, {N(start)}, [{changes}]);\n");
                }
                if (graphic.Code is { } code)
                    js.Append($"  {{ const sub = gsap.timeline(); ((svg, tl, ctx) => {{\n{code}\n  }})(document.querySelector({S($"[data-id=\"{e.Id}\"] svg")}), sub, {{ ...ctx, beats: [{string.Join(", ", (scene.BeatTimes ?? [0]).Select(N))}] }}); tl.add(sub, {N(start)}); }}\n");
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
        var windows = Windows(scenes, vocabularies);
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

    [GeneratedRegex("""(?:[\p{L}\d-]+\.)+\p{L}{2,}|\d(?:[\d ]*\d)?(?: (?:тыс\.|млн|млрд))?(?: ?₽|%)|\+?\d[\d ()-]{5,}\d|\d+ (?:дн(?:ей|я|ь)|минут[аы]?|мин\.|час(?:а|ов)?|лет|года?|месяц(?:а|ев)?|недел[ьию]|раз|шт\.)|\p{L}{1,3}/\p{L}{1,3}""")]
    private static partial Regex Whole();

    [GeneratedRegex("""([^{}]+)(\{[^{}]*\})""")]
    private static partial Regex Rule();

    [GeneratedRegex("""(brightness\(\s*|\bopacity\s*:\s*)(\d*\.?\d+)""")]
    private static partial Regex Dimming();

    [GeneratedRegex("\\bid=\"([^\"]+)\"")]
    private static partial Regex SvgId();

    [GeneratedRegex("""(\bid="|url\(#|href="#)([A-Za-z0-9_\-]+)""")]
    private static partial Regex SvgReference();
}
