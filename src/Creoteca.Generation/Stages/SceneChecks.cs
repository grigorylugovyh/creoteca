using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Render.Dictionaries;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public sealed record PresetUse(string Preset, double At = 0, double? Duration = null, string? Ease = null, JsonElement? Params = null);

public sealed record StateChange(double At, string State, double Duration);

public sealed record GraphicSpec(string Role, string What, Dictionary<string, string> States, string? Svg = null, JsonElement? Values = null, string? Code = null);

public sealed record SceneStep(string StepId, double Start, double End, string? Frame = null);

public sealed record SceneElement(
    string Id,
    string What,
    string Purpose,
    string? Text = null,
    string? Asset = null,
    string? Graphic = null,
    string? State = null,
    List<StateChange>? States = null,
    string? Role = null,
    string? Font = null,
    int? MaxLines = null,
    int? Layer = null,
    bool? Bleed = null,
    string? AttachTo = null,
    PresetUse? Enter = null,
    PresetUse? Exit = null,
    List<PresetUse>? Effects = null,
    double? MaxWidth = null);

public sealed record DirectedScene(
    string Id,
    string Role,
    double Duration,
    List<SceneStep> Steps,
    List<SceneElement> Elements,
    string Layout,
    bool? Only30 = null,
    PresetUse? TransitionIn = null,
    List<PresetUse>? Effects = null);

public sealed record SceneDirection(
    string Metaphor,
    string Motif,
    string Mood,
    DirectionPalette Palette,
    DirectionFonts Fonts,
    string Motion,
    string Signature,
    List<DirectionDevice> Devices,
    Dictionary<string, GraphicSpec> Graphics,
    List<DirectedScene> Scenes,
    string? Structure = null);

public static partial class SceneChecks
{
    public const double ShortSeconds = 15;
    public const double LongSeconds = 30;
    public const int MaxSupportGraphics = 3;
    const double Tolerance = 0.01;

    public static IReadOnlyList<HardRule> Rules =>
    [
        new("scenes.roles", "первая сцена — hook, последняя — poster, остальные — body; hook и poster по одной"),
        new("scenes.hook", $"сцена hook длится от {N(DirectionStage.MinHookSeconds)} до {N(DirectionStage.MaxHookSeconds)} с"),
        new("scenes.only30", "only30 ставится только на сцену body целиком: hook и poster одинаковые в версиях 15 и 30 с"),
        new("scenes.duration", $"сумма длительностей сцен без only30 — ровно {N(ShortSeconds)} с, всех сцен — ровно {N(LongSeconds)} с"),
        new("scenes.steps", "шаги сцены идут подряд: первый start = 0, каждый следующий start = end прошлого, последний end = duration сцены; stepId — id шага сценария"),
        new("scenes.script", "каждый шаг сценария есть в какой-то сцене; шаг версии 15 с — в сцене без only30"),
        new("scenes.ids", "id элемента уникален во всём плане: элементы не переходят из сцены в сцену, в другой сцене — свой элемент со своим id"),
        new("scenes.element", "элемент — ровно одно из трёх: text, asset (фото с сайта) или graphic (графика из graphics)"),
        new("scenes.time", "время элемента — от 0 до duration своей сцены; exit.at позже enter.at; смены состояний графики — по порядку и внутри сцены"),
        new("scenes.preset", "enter и exit — пресеты словаря входов, effects — словаря эффектов, transitionIn — словаря переходов, только тех, что работают между сценами; параметры — только описанные, в их диапазоне; у первой сцены transitionIn нет"),
        new("scenes.graphic", "graphic — ключ из graphics; state и states[].state — имена его состояний"),
        new("graphics.count", $"в graphics ровно одна графика role hero — главный предмет — и до {MaxSupportGraphics} role support"),
        new("scenes.layer", "слои кадра (.canvas, .safe, шаги) только раскладывают элементы: фон, цвет, обводки, тени и фильтры пиши правилом [data-slot] у элемента; фон кадра — цвет палитры, фото bleed или графика"),
    ];

    public static IEnumerable<DirectedScene> Scenes(SceneDirection plan, int duration) =>
        (plan.Scenes ?? []).Where(s => duration > ShortSeconds || s.Only30 != true);

    public static List<string> Check(SceneDirection plan, IReadOnlyList<string> scriptSteps, IReadOnlySet<string> shortSteps, Vocabularies vocabularies)
    {
        var errors = new List<string>();
        var scenes = plan.Scenes ?? [];
        var graphics = plan.Graphics ?? [];

        var heroes = graphics.Count(g => g.Value.Role == "hero");
        var supports = graphics.Count(g => g.Value.Role == "support");
        if (heroes != 1 || supports > MaxSupportGraphics || heroes + supports != graphics.Count)
            errors.Add(Fail("graphics.count", $"/graphics: {heroes} hero and {supports} support of {graphics.Count}; keep exactly one hero and up to {MaxSupportGraphics} support, role is hero or support"));

        for (var i = 0; i < scenes.Count; i++)
        {
            var scene = scenes[i];
            var path = $"/scenes/{i}";
            var expected = i == 0 ? "hook" : i == scenes.Count - 1 ? "poster" : "body";
            if (scene.Role != expected)
                errors.Add(Fail("scenes.roles", $"{path}/role: \"{scene.Role}\" — scene {i + 1} of {scenes.Count} must be {expected}: the video opens with one hook scene and ends with one poster scene"));
            if (scene.Role == "hook" && (scene.Duration < DirectionStage.MinHookSeconds - Tolerance || scene.Duration > DirectionStage.MaxHookSeconds + Tolerance))
                errors.Add(Fail("scenes.hook", $"{path}/duration: the hook lasts {N(scene.Duration)} s, keep it from {N(DirectionStage.MinHookSeconds)} to {N(DirectionStage.MaxHookSeconds)} s"));
            if (scene.Only30 == true && scene.Role != "body")
                errors.Add(Fail("scenes.only30", $"{path}/only30: only a body scene can be left out of the 15 s version; {scene.Role} is the same in both"));
            if (i == 0 && scene.TransitionIn is not null)
                errors.Add(Fail("scenes.preset", $"{path}/transitionIn: the first scene starts the video and has no transition"));
            if (scene.TransitionIn is { } transition)
            {
                var between = vocabularies.Transitions.Entries.Where(e => e.Script is not null).Select(e => e.Id).ToList();
                if (!between.Contains(transition.Preset))
                    errors.Add(Fail("scenes.preset", $"{path}/transitionIn/preset: \"{transition.Preset}\" is not a transition between scenes, use one of: {string.Join(", ", between)}"));
                else
                    errors.AddRange(Preset(vocabularies.Transitions, transition, $"{path}/transitionIn"));
            }
            foreach (var (effect, k) in (scene.Effects ?? []).Select((e, k) => (e, k)))
                errors.AddRange(Preset(vocabularies.Effects, effect, $"{path}/effects/{k}"));
            foreach (Match rule in CssRule().Matches(scene.Layout ?? ""))
                if (!rule.Groups[1].Value.Contains("[data-slot") && Painted().Match(rule.Groups[2].Value) is { Success: true } paint)
                    errors.Add(Fail("scenes.layer", $"{path}/layout: \"{rule.Groups[1].Value.Trim()}\" sets {paint.Groups[1].Value}, but the layers of the frame are not drawn in the video, only elements are; give the color, background or border to an element with a [data-slot] rule, a background of the frame is the palette color, a bleed photo or a graphic"));
            CheckSteps(scene, path, scriptSteps, shortSteps, errors);
            for (var k = 0; k < (scene.Elements ?? []).Count; k++)
                CheckElement(scene, scene.Elements![k], $"{path}/elements/{k}", graphics, vocabularies, errors);
        }

        var seen = new HashSet<string>();
        for (var i = 0; i < scenes.Count; i++)
            for (var k = 0; k < (scenes[i].Elements ?? []).Count; k++)
                if (!seen.Add(scenes[i].Elements![k].Id ?? ""))
                    errors.Add(Fail("scenes.ids", $"/scenes/{i}/elements/{k}/id: \"{scenes[i].Elements![k].Id}\" is already used; elements do not cross scenes, give this one its own id"));

        foreach (var duration in new[] { ShortSeconds, LongSeconds })
        {
            var sum = Scenes(plan, (int)duration).Sum(s => s.Duration);
            if (Math.Abs(sum - duration) > Tolerance)
                errors.Add(Fail("scenes.duration", $"/scenes: the {N(duration)} s version {(duration == ShortSeconds ? "(scenes without only30) " : "(all scenes) ")}lasts {N(sum)} s; make it exactly {N(duration)} s"));
        }

        var placed = scenes.SelectMany(s => s.Steps ?? []).Select(s => s.StepId).ToHashSet();
        var missing = scriptSteps.Where(s => !placed.Contains(s)).ToList();
        if (missing.Count > 0)
            errors.Add(Fail("scenes.script", $"/scenes: script steps {string.Join(", ", missing)} are in no scene; every script step is shown"));
        return errors;
    }

    static void CheckSteps(DirectedScene scene, string path, IReadOnlyList<string> scriptSteps, IReadOnlySet<string> shortSteps, List<string> errors)
    {
        var steps = scene.Steps ?? [];
        if (steps.Count == 0)
        {
            errors.Add(Fail("scenes.steps", $"{path}/steps: a scene shows at least one script step"));
            return;
        }
        for (var j = 0; j < steps.Count; j++)
        {
            var step = steps[j];
            var expectedStart = j == 0 ? 0 : steps[j - 1].End;
            if (Math.Abs(step.Start - expectedStart) > Tolerance)
                errors.Add(Fail("scenes.steps", $"{path}/steps/{j}/start: {N(step.Start)} s, the step starts at {N(expectedStart)} s, right after the previous one"));
            if (j == steps.Count - 1 && Math.Abs(step.End - scene.Duration) > Tolerance)
                errors.Add(Fail("scenes.steps", $"{path}/steps/{j}/end: {N(step.End)} s, the last step ends with the scene at {N(scene.Duration)} s"));
            if (step.End <= step.Start)
                errors.Add(Fail("scenes.steps", $"{path}/steps/{j}/end: {N(step.End)} s is not after start {N(step.Start)} s"));
            if (!scriptSteps.Contains(step.StepId))
                errors.Add(Fail("scenes.steps", $"{path}/steps/{j}/stepId: \"{step.StepId}\" is not a script step, use one of: {string.Join(", ", scriptSteps)}"));
            else if (scene.Only30 == true && shortSteps.Contains(step.StepId))
                errors.Add(Fail("scenes.script", $"{path}/steps/{j}/stepId: {step.StepId} is in the 15 s version, so its scene cannot be only30"));
        }
    }

    static void CheckElement(DirectedScene scene, SceneElement e, string path, Dictionary<string, GraphicSpec> graphics, Vocabularies vocabularies, List<string> errors)
    {
        var kinds = new[] { e.Text, e.Asset, e.Graphic }.Count(v => !string.IsNullOrWhiteSpace(v));
        if (kinds != 1)
            errors.Add(Fail("scenes.element", $"{path}: #{e.Id} sets {kinds} of text, asset and graphic; set exactly one"));
        if (e.Graphic is { } name)
        {
            if (!graphics.TryGetValue(name, out var graphic))
                errors.Add(Fail("scenes.graphic", $"{path}/graphic: \"{name}\" is not in graphics, use one of: {string.Join(", ", graphics.Keys)}"));
            else
            {
                if (e.State is { } state && !graphic.States.ContainsKey(state))
                    errors.Add(Fail("scenes.graphic", $"{path}/state: \"{state}\" is not a state of {name}, use one of: {string.Join(", ", graphic.States.Keys)}"));
                for (var k = 0; k < (e.States ?? []).Count; k++)
                    if (!graphic.States.ContainsKey(e.States![k].State))
                        errors.Add(Fail("scenes.graphic", $"{path}/states/{k}/state: \"{e.States[k].State}\" is not a state of {name}, use one of: {string.Join(", ", graphic.States.Keys)}"));
            }
        }
        var previous = 0.0;
        for (var k = 0; k < (e.States ?? []).Count; k++)
        {
            var change = e.States![k];
            if (change.At < previous - Tolerance || change.At + change.Duration > scene.Duration + Tolerance)
                errors.Add(Fail("scenes.time", $"{path}/states/{k}/at: {N(change.At)} s; state changes go in order and end inside the scene (0–{N(scene.Duration)} s)"));
            previous = change.At + change.Duration;
        }
        if (e.Enter is { } enter)
        {
            errors.AddRange(Preset(vocabularies.Enter, enter, $"{path}/enter"));
            if (enter.At < 0 || enter.At > scene.Duration + Tolerance)
                errors.Add(Fail("scenes.time", $"{path}/enter/at: {N(enter.At)} s is outside the scene (0–{N(scene.Duration)} s)"));
        }
        if (e.Exit is { } exit)
        {
            errors.AddRange(Preset(vocabularies.Enter, exit, $"{path}/exit"));
            if (exit.At > scene.Duration + Tolerance)
                errors.Add(Fail("scenes.time", $"{path}/exit/at: {N(exit.At)} s is after the scene ends at {N(scene.Duration)} s; elements do not cross scenes"));
            else if (exit.At <= (e.Enter?.At ?? 0))
                errors.Add(Fail("scenes.time", $"{path}/exit/at: {N(exit.At)} s is not after enter at {N(e.Enter?.At ?? 0)} s"));
        }
        for (var k = 0; k < (e.Effects ?? []).Count; k++)
            errors.AddRange(Preset(vocabularies.Effects, e.Effects![k], $"{path}/effects/{k}"));
    }

    static IEnumerable<string> Preset(Vocabulary vocabulary, PresetUse use, string path) =>
        vocabulary.Validate(use.Preset, use.Params, path).Select(error => Fail("scenes.preset", error));

    static string Fail(string code, string message) => message;

    static string N(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"([^{}]+)\{([^{}]*)\}")]
    private static partial Regex CssRule();

    [GeneratedRegex(@"(?<![-\w])(background(?:-color|-image)?|color|border(?:-[a-z]+)*|outline|box-shadow|text-shadow|filter|backdrop-filter|opacity)\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex Painted();
}
