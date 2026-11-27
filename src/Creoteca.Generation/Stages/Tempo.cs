using System.Globalization;
using Creoteca.Render.Dictionaries;

namespace Creoteca.Generation.Stages;

public sealed record TimedPlan(SceneDirection Plan, List<string> Errors, List<string> Notes);

public static class Tempo
{
    public const double TextMove = 0.8;
    public const double TextFade = 0.3;
    public const double MaxRatio = 1.6;
    public const double QuietBeat = 0.3;
    public const double FinaleHold = 2.6;
    public const double MaxScene = 8;
    public const double StateSeconds = 0.8;
    public const double Legible = 0.5;
    public const double PreferredHook = 2.5;
    public const double MaxSqueeze = 0.8;
    const double Merge = 0.25;
    const double Tolerance = 0.001;

    sealed record Beat(double Need, double Weight);

    public static TimedPlan Apply(SceneDirection plan, Vocabularies vocabularies)
    {
        var errors = new List<string>();
        var notes = new List<string>();
        var scenes = plan.Scenes ?? [];
        if (scenes.Count == 0)
            return new(plan, errors, notes);
        if (!HasBeats(scenes))
            scenes = [.. scenes.Select(FromSeconds)];
        scenes = [.. scenes.Select(s => Capped(s, vocabularies, notes))];
        var windows = scenes.Select(s => s.TransitionIn is { } t ? Seconds(t, vocabularies.Transitions) : 0).ToList();
        double Out(int i)
        {
            var next = i + 1 < scenes.Count ? windows[i + 1] : 0;
            var shortNext = scenes.FindIndex(i + 1, s => s.Only30 != true);
            return scenes[i].Only30 != true && shortNext > 0 ? Math.Max(next, windows[shortNext]) : next;
        }
        var beats = scenes.Select((s, i) => Beats(s, i, windows[i], Out(i), vocabularies, errors)).ToList();
        var durations = Durations(plan, scenes, beats, vocabularies, errors, notes);
        var timed = scenes.Select((s, i) => Place(s, beats[i], durations[i], windows[i], Out(i), vocabularies)).ToList();
        var result = plan with { Scenes = timed };
        notes.AddRange(Ratios(result));
        return new(result, errors, notes);
    }

    static bool HasBeats(List<DirectedScene> scenes) => scenes.Any(s =>
        s.Duration <= 0
        || (s.Steps ?? []).Any(x => x.Beat is not null)
        || (s.Elements ?? []).Any(e => e.Enter?.Beat is not null || e.Exit?.Beat is not null || (e.States ?? []).Any(c => c.Beat is not null)));

    static DirectedScene FromSeconds(DirectedScene scene)
    {
        var elements = scene.Elements ?? [];
        var points = elements.Where(e => e.Enter is not null).Select(e => e.Enter!.At)
            .Concat(elements.SelectMany(e => e.States ?? []).Select(c => c.At))
            .Concat((scene.Steps ?? []).Skip(1).Select(s => s.Start))
            .Order().ToList();
        var first = points.Count > 0 ? points[0] : 0;
        if (points.Count == 0 || elements.Any(e => e.Exit is { } x && x.At < first))
            points.Insert(0, 0);
        var times = new List<double>();
        foreach (var t in points)
            if (times.Count == 0 || t - times[^1] > Merge)
                times.Add(t);
        int BeatOf(double t) => Math.Max(0, times.FindLastIndex(b => b <= t + Merge));
        foreach (var x in elements.Where(e => e.Exit is not null).Select(e => (e.Exit!.At, Enter: e.Enter is { } n ? BeatOf(n.At) : 0)).OrderBy(x => x.At))
            if (!times.Where((b, i) => i > x.Enter && b >= x.At - Merge).Any() && x.At > times[x.Enter] + Merge)
                times.Add(x.At);
        times.Sort();

        var steps = new List<SceneStep>();
        foreach (var step in scene.Steps ?? [])
        {
            var beat = steps.Count == 0 ? 0 : Math.Max(BeatOf(step.Start), steps[^1].Beat!.Value + 1);
            steps.Add(step with { Beat = beat });
        }
        return scene with
        {
            Steps = steps,
            Elements = [.. elements.Select(e =>
            {
                var enter = e.Enter is { } n ? BeatOf(n.At) : 0;
                var exit = e.Exit is { } x ? Enumerable.Range(0, times.Count).FirstOrDefault(i => i > enter && times[i] >= x.At - Merge, -1) : -1;
                return e with
                {
                    Enter = e.Enter is { } m ? m with { Beat = enter } : null,
                    Exit = exit >= 0 ? e.Exit! with { Beat = exit } : null,
                    States = e.States is { } states ? [.. states.Select(c => c with { Beat = BeatOf(c.At) })] : null,
                };
            })],
        };
    }

    static DirectedScene Capped(DirectedScene scene, Vocabularies vocabularies, List<string> notes) => scene with
    {
        Elements = [.. (scene.Elements ?? []).Select(e => e.Text is null ? e : e with
        {
            Enter = Cap(e, e.Enter, "enters", vocabularies, notes),
            Exit = Cap(e, e.Exit, "leaves", vocabularies, notes),
        })],
    };

    static PresetUse? Cap(SceneElement e, PresetUse? use, string verb, Vocabularies vocabularies, List<string> notes)
    {
        if (use is null)
            return null;
        var seconds = Seconds(use, vocabularies.Enter);
        var cap = Math.Max(TextMove, vocabularies.Enter.Find(use.Preset)?.Duration ?? 0);
        if (seconds <= cap + Tolerance)
            return use;
        notes.Add($"#{e.Id} {verb} in {N(cap)} s instead of {N(seconds)} s: a text comes and goes quickly");
        return use with { Duration = cap };
    }

    static int Count(DirectedScene scene) => 1 + new[] { 0 }
        .Concat((scene.Steps ?? []).Select(s => s.Beat ?? 0))
        .Concat((scene.Elements ?? []).SelectMany(e => new[] { e.Enter?.Beat ?? 0, e.Exit?.Beat ?? 0 }.Concat((e.States ?? []).Select(c => c.Beat ?? 0))))
        .Max();

    static List<Beat> Beats(DirectedScene scene, int index, double windowIn, double windowOut, Vocabularies vocabularies, List<string> errors)
    {
        var path = $"/scenes/{index}";
        var elements = scene.Elements ?? [];
        var steps = scene.Steps ?? [];
        for (var j = 0; j < steps.Count; j++)
            if (j == 0 && (steps[j].Beat ?? 0) != 0 || j > 0 && (steps[j].Beat is not { } beat || beat <= (steps[j - 1].Beat ?? 0)))
                errors.Add(Fail("scenes.steps", $"{path}/steps/{j}/beat: {(steps[j].Beat?.ToString() ?? "none")}; the first step starts on beat 0, each next step on a later beat"));
        for (var k = 0; k < elements.Count; k++)
            if (elements[k].Exit is { Beat: { } leaves } && leaves <= (elements[k].Enter?.Beat ?? 0))
                errors.Add(Fail("scenes.time", $"{path}/elements/{k}/exit/beat: {leaves} is not after the beat {elements[k].Enter?.Beat ?? 0} it enters on"));

        double Enter(SceneElement e) => e.Enter is { } enter ? Seconds(enter, vocabularies.Enter) : e.Text is not null && windowIn > 0 ? TextFade : 0;
        var texts = elements.Where(e => e.Text is not null).ToList();
        var count = Count(scene);
        var beats = new List<Beat>();
        for (var k = 0; k < count; k++)
        {
            var entering = elements.Where(e => (e.Enter?.Beat ?? 0) == k).ToList();
            var said = entering.Where(e => e.Text is not null).ToList();
            var arrive = said.Count > 0 ? said.Max(Enter) * Legible : 0;
            var read = said.Count > 0 ? said.Max(e => Math.Max(TextGuide.MinSeconds, QualityRules.Words(e.Text) / TextGuide.WordsPerSecond)) : 0;
            var leave = k + 1 < count
                ? texts.Where(e => e.Exit?.Beat == k + 1).Select(e => Seconds(e.Exit!, vocabularies.Enter)).DefaultIfEmpty(0).Max()
                : windowOut > 0 && texts.Any(e => e.Exit?.Beat is null) ? TextFade : 0;
            var lead = k == 0 ? windowIn / 2 : 0;
            var hold = scene.Holds?.GetValueOrDefault(k.ToString(CultureInfo.InvariantCulture));
            var weight = said.Count > 0 ? hold == "long" ? 2 : hold == "short" ? 0.5 : 1 : hold == "long" ? 1 : 0;
            var finale = scene.Role == "poster" && k == count - 1 ? FinaleHold : 0;
            var change = k + 1 < count ? elements.SelectMany(e => e.States ?? []).Where(c => (c.Beat ?? 0) == k).Select(c => c.Duration > 0 ? c.Duration : StateSeconds).DefaultIfEmpty(0).Max() : 0;
            beats.Add(new(Math.Max(Math.Max(Math.Max(QuietBeat, lead + arrive + read) + leave, lead + finale), lead + change), weight));
        }
        return beats;
    }

    static double[] Durations(SceneDirection plan, List<DirectedScene> scenes, List<List<Beat>> beats, Vocabularies vocabularies, List<string> errors, List<string> notes)
    {
        var needs = beats.Select(b => b.Sum(x => x.Need)).ToArray();
        var durations = new double[scenes.Count];
        for (var i = 0; i < scenes.Count; i++)
        {
            if (scenes[i].Role != "hook")
                continue;
            if (needs[i] * MaxSqueeze > DirectionStage.MaxHookSeconds + Tolerance)
                errors.Add(Fail("scenes.hook", $"/scenes/{i}: the hook needs {N(needs[i])} s to show its beats and let its text be read, a hook lasts at most {N(DirectionStage.MaxHookSeconds)} s; cut words or beats"));
            else if (needs[i] > DirectionStage.MaxHookSeconds + Tolerance)
                notes.Add($"the hook needs {N(needs[i])} s to let its text be read and gets {N(DirectionStage.MaxHookSeconds)} s: its text is read faster");
            durations[i] = Math.Round(Math.Clamp(Math.Max(needs[i], PreferredHook), DirectionStage.MinHookSeconds, DirectionStage.MaxHookSeconds), 2);
        }

        var (first, last, peak) = Profile(vocabularies, plan.Tempo);
        var bodies = Enumerable.Range(0, scenes.Count).Where(i => scenes[i].Role == "body").ToList();
        double Weight(int i)
        {
            var at = bodies.IndexOf(i);
            if (at < 0)
                return 1;
            var weight = bodies.Count > 1 ? first + (last - first) * at / (bodies.Count - 1) : 1;
            return scenes[i].Peak == true ? weight * peak : weight;
        }

        var hooks = Enumerable.Range(0, scenes.Count).Where(i => scenes[i].Role == "hook").Sum(i => durations[i]);
        var shortScenes = Enumerable.Range(0, scenes.Count).Where(i => scenes[i].Role != "hook" && scenes[i].Only30 != true).ToList();
        var longScenes = Enumerable.Range(0, scenes.Count).Where(i => scenes[i].Only30 == true).ToList();
        Fill(shortScenes, SceneChecks.ShortSeconds - hooks, $"the {N(SceneChecks.ShortSeconds)} s version");
        if (plan.Only15 == true)
            foreach (var i in longScenes)
                errors.Add(Fail("scenes.only30", $"/scenes/{i}/only30: the video is made for 15 s only, there is no 30 s version; remove the scene or its only30"));
        else if (longScenes.Count == 0)
            errors.Add(Fail("scenes.duration", $"/scenes: no body scene is only30, so the {N(SceneChecks.LongSeconds)} s version would repeat the {N(SceneChecks.ShortSeconds)} s one; mark the body scenes that make up the other {N(SceneChecks.LongSeconds - SceneChecks.ShortSeconds)} s with only30"));
        else
            Fill(longScenes, SceneChecks.LongSeconds - SceneChecks.ShortSeconds, $"the only30 scenes of the {N(SceneChecks.LongSeconds)} s version");
        foreach (var i in Enumerable.Range(0, scenes.Count).Where(i => scenes[i].Role == "body" && durations[i] > MaxScene + Tolerance))
            errors.Add(Fail("scenes.duration", $"/scenes/{i}: scene {scenes[i].Id} would last {N(durations[i])} s, longer than {N(MaxScene)} s: one long scene stands still; split its beats into more {(scenes[i].Only30 == true ? "only30 " : "")}body scenes"));
        return durations;

        void Fill(List<int> group, double budget, string what)
        {
            if (group.Count == 0)
                return;
            var need = group.Sum(i => needs[i]);
            if (need > budget + Tolerance)
            {
                if (need * MaxSqueeze > budget + Tolerance)
                    errors.Add(Fail("scenes.duration", $"/scenes: {what} need {N(need)} s to show their beats and let their text be read, longer than {N(budget)} s; cut words or beats in scenes {string.Join(", ", group.Select(i => scenes[i].Id))}"));
                else
                    notes.Add($"{what} need {N(need)} s to let their text be read and get {N(budget)} s: their text is read faster");
                foreach (var i in group)
                    durations[i] = needs[i] * budget / need;
                return;
            }
            double Sum(double level) => group.Sum(i => Math.Max(needs[i], level * Weight(i)));
            var (low, high) = (0.0, budget / group.Min(Weight));
            for (var step = 0; step < 100; step++)
            {
                var middle = (low + high) / 2;
                if (Sum(middle) < budget)
                    low = middle;
                else
                    high = middle;
            }
            foreach (var i in group)
                durations[i] = Math.Round(Math.Max(needs[i], high * Weight(i)), 2);
            var longest = group.MaxBy(i => durations[i]);
            durations[longest] = Math.Round(durations[longest] + budget - group.Sum(i => durations[i]), 2);
        }
    }

    static (double First, double Last, double Peak) Profile(Vocabularies vocabularies, string? tempo)
    {
        var variant = vocabularies.Axes.TryGetValue("tempo", out var axis) ? axis.Find(tempo ?? "even") ?? axis.Find("even") : null;
        double Value(string key) => variant?.Params.TryGetValue(key, out var param) == true ? param.Default.GetDouble() : 1;
        return (Value("first"), Value("last"), Value("peak"));
    }

    static DirectedScene Place(DirectedScene scene, List<Beat> beats, double duration, double windowIn, double windowOut, Vocabularies vocabularies)
    {
        var need = beats.Sum(b => b.Need);
        var spare = duration - need;
        var weights = beats.Sum(b => b.Weight);
        if (weights <= 0)
            (beats, weights) = ([.. beats.Select(b => b with { Weight = 1 })], beats.Count);
        var starts = new double[beats.Count];
        var at = 0.0;
        for (var k = 0; k < beats.Count; k++)
        {
            starts[k] = Math.Round(at, 3);
            at += spare >= 0 ? beats[k].Need + spare * beats[k].Weight / weights : beats[k].Need * duration / need;
        }
        double Start(int? beat) => starts[Math.Clamp(beat ?? 0, 0, starts.Length - 1)];

        var steps = (scene.Steps ?? []).Select((s, j) => s with { Beat = s.Beat ?? (j == 0 ? 0 : null) }).ToList();
        var placedSteps = steps.Select((s, j) => s with
        {
            Start = Start(s.Beat),
            End = j + 1 < steps.Count ? Start(steps[j + 1].Beat) : duration,
        }).ToList();

        return scene with
        {
            Duration = duration,
            BeatTimes = [.. starts],
            Steps = placedSteps,
            Effects = Spread(scene.Effects, duration, Start, vocabularies),
            Elements = [.. (scene.Elements ?? []).Select(e =>
            {
                var enter = e.Enter is { } n ? n with { At = Start(n.Beat), Beat = n.Beat ?? 0 }
                    : e.Text is not null && windowIn > 0 ? new PresetUse("fade", 0, TextFade, Beat: 0)
                    : null;
                var exit = e.Exit is { Beat: { } leaves } x ? x with { At = Math.Round(Math.Max(Start(leaves) - Seconds(x, vocabularies.Enter), (enter?.At ?? 0) + 0.1), 3) }
                    : e.Text is not null && windowOut > 0 ? new PresetUse("fade", Math.Round(duration - TextFade, 3), TextFade)
                    : null;
                var states = e.States is { } changes ? [.. changes.Select(c =>
                {
                    var from = Start(c.Beat);
                    return c with { At = from, Duration = Math.Round(Math.Min(c.Duration > 0 ? c.Duration : StateSeconds, duration - from), 3), Beat = c.Beat ?? 0 };
                })] : (List<StateChange>?)null;
                return e with { Enter = enter, Exit = exit, States = states, Effects = Spread(e.Effects, duration, Start, vocabularies) };
            })],
        };
    }

    static List<PresetUse>? Spread(List<PresetUse>? effects, double duration, Func<int?, double> start, Vocabularies vocabularies) =>
        effects is null ? null : [.. effects.Select(f => f with
        {
            At = start(f.Beat),
            Duration = Math.Round(vocabularies.Effects.Find(f.Preset) is { Continuous: false } once ? Math.Min(f.Duration ?? once.Duration ?? 0, duration - start(f.Beat)) : duration - start(f.Beat), 3),
        })];

    static IEnumerable<string> Ratios(SceneDirection plan)
    {
        var said = new HashSet<string>();
        foreach (var version in SceneChecks.Durations(plan))
        {
            var scenes = SceneChecks.Scenes(plan, version).ToList();
            for (var i = 1; i < scenes.Count; i++)
            {
                var (a, b) = (scenes[i - 1], scenes[i]);
                if (a.Role != "body" || b.Role != "body")
                    continue;
                var ratio = Math.Max(a.Duration, b.Duration) / Math.Min(a.Duration, b.Duration);
                if (ratio > MaxRatio + Tolerance && said.Add($"{a.Id}/{b.Id}"))
                    yield return $"scenes {a.Id} ({N(a.Duration)} s) and {b.Id} ({N(b.Duration)} s) differ {N(ratio)}× in length; neighbour scenes read smoothly within {N(MaxRatio)}×";
            }
        }
    }

    static double Seconds(PresetUse use, Vocabulary vocabulary) => use.Duration ?? vocabulary.Find(use.Preset)?.Duration ?? 0;

    static string Fail(string code, string message) => message;

    static string N(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);
}
