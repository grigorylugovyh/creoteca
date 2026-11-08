using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record DirectionPalette(string Background, string Text, string Accent, List<string>? Extra = null);

public sealed record DirectionFonts(string Heading, string Body);

public sealed record DirectionDevice(string Id, string Purpose, string Step);

public sealed record BeatElement(string What, string Verb);

public sealed record BeatEvent(double At, string Id, string Element, string Action, string Kind);

public sealed record StoryboardFrame(
    string StepId,
    string Frame,
    string Transition,
    double? Start = null,
    double? End = null,
    string? Subject = null,
    string? Layers = null,
    List<BeatElement>? Elements = null,
    string? TransitionType = null,
    string? Scale = null,
    List<BeatEvent>? Events = null);

public sealed record CreativeDirection(
    string Metaphor,
    string Motif,
    string Mood,
    DirectionPalette Palette,
    DirectionFonts Fonts,
    string Motion,
    string Signature,
    List<DirectionDevice> Devices,
    List<StoryboardFrame> Storyboard,
    string? Rhythm = null,
    string? Structure = null);

public static partial class DeviceCatalog
{
    public static IReadOnlyDictionary<string, string> Parse(string body)
    {
        var headings = Heading().Matches(body).ToList();
        var sections = new Dictionary<string, string>();
        for (var i = 0; i < headings.Count; i++)
        {
            var end = i + 1 < headings.Count ? headings[i + 1].Index : body.Length;
            sections[headings[i].Groups[1].Value] = body[headings[i].Index..end].Trim();
        }
        return sections;
    }

    public static string Sections(string body, IEnumerable<string> ids)
    {
        var catalog = Parse(body);
        return string.Join("\n\n", ids.Distinct().Where(catalog.ContainsKey).Select(id => catalog[id]));
    }

    [GeneratedRegex(@"^### ([a-z0-9-]+)\s*$", RegexOptions.Multiline)]
    private static partial Regex Heading();
}

public sealed partial class DirectionStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Direction";
    public const int MaxDevices = 7;
    public const int MaxOutputTokens = 16000;
    const double MinTextContrast = 4.5;
    const int MinElements = 3;
    const double MinAccentSaturation = 0.25;
    const double TimeTolerance = 0.05;

    public static readonly string[] Scales = ["full", "large", "medium"];

    public static double? MinShare(string? scale) => scale switch { "full" => 0.9, "large" => 0.6, "medium" => 0.35, _ => null };

    public static readonly string[] Transitions = ["cut", "crossfade", "push", "zoom-through", "blur", "iris", "wipe", "blinds", "color-dip", "light-leak", "morph", "carry", "hold"];

    public static readonly string[] Fonts = ["Inter", "Manrope", "Golos Text", "Onest", "Montserrat", "PT Serif", "Unbounded", "Oswald", "Comfortaa", "Cormorant Garamond", "Playfair Display"];

    public static string ShotList(CreativeDirection direction, VideoScript script)
    {
        static string N(double? value) => value?.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.') ?? "?";
        var lines = new List<string> { $"{direction.Structure ?? "one-scene"}: {direction.Signature}" };
        foreach (var beat in direction.Storyboard ?? [])
        {
            lines.Add($"{N(beat.Start)}–{N(beat.End)} с · {beat.StepId} · {script.Steps.FirstOrDefault(s => s.Id == beat.StepId)?.ScreenText}");
            lines.AddRange((beat.Events ?? []).OrderBy(e => e.At).Select(e => $"  {e.At.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}  {e.Element} — {e.Action}  #{e.Id}"));
        }
        return string.Join("\n", lines);
    }

    public async Task<StageResult<CreativeDirection>> RunAsync(SiteFacts facts, Brief brief, VideoScript script, string format, string sourceRunId, string model, PromptTemplate? prompt = null, int duration = 15, string? wishes = null, HeroObject? hero = null)
    {
        var needed = script.Steps.Sum(s => QualityRules.BeatSeconds(s.ScreenText));
        if (needed > duration)
            return new(null, false, "", 0, [$"script: on-screen text needs at least {Seconds(needed)} s with reading time and transitions, the video lasts {duration} s; rerun the Script stage with shorter texts"]);
        prompt ??= prompts.Latest("direction", "default");
        var devices = prompts.Latest("shared", "devices").Body;
        var catalog = DeviceCatalog.Parse(devices);
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
                ["brand"] = facts.BrandName,
                ["palette"] = $"фон {facts.Colors.Background}, текст {facts.Colors.Text}, акцент {facts.Colors.Accent}",
                ["format"] = format,
                ["duration"] = duration.ToString(),
                ["timing"] = string.Join("\n", script.Steps.Select(st => $"- {st.Id}: {Words(script, st.Id)} {WordForm(Words(script, st.Id))}, не меньше {Seconds(Needed(Words(script, st.Id)))} с"))
                    + $"\nСумма минимумов — {Seconds(script.Steps.Sum(st => Needed(Words(script, st.Id))))} с из {duration} с; остаток распредели между пиком и финалом.",
                ["transitions"] = string.Join(", ", Transitions),
                ["fonts"] = string.Join(", ", Fonts),
                ["devices"] = devices,
                ["maxDevices"] = MaxDevices.ToString(),
                ["wishes"] = string.IsNullOrWhiteSpace(wishes) ? "нет" : wishes,
                ["hero"] = hero is null ? "не задан: выбери сам один предмет, который несёт сюжет" : $"{hero.Object}: {string.Join(" → ", hero.States)}",
            },
            model,
            new { sourceRun = sourceRunId, format, duration, script, brief, facts, wishes, hero },
            prompts.Latest("shared", "fix"),
            Temperature: 0.9,
            Schema: Schemas.Load(prompt.SchemaOr("direction")),
            MaxOutputTokens: MaxOutputTokens);
        return await runner.RunAsync(call, reply => Check(reply, script, catalog, duration, facts.Colors.Accent));
    }

    static StageCheck<CreativeDirection> Check(string reply, VideoScript script, IReadOnlyDictionary<string, string> catalog, int duration, string brandAccent)
    {
        var parsed = JsonReply.Parse<CreativeDirection>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var direction = parsed.Value!;
        var errors = new List<string>();
        foreach (var (field, value) in new[] { ("metaphor", direction.Metaphor), ("motif", direction.Motif), ("motion", direction.Motion), ("signature", direction.Signature) })
            if (string.IsNullOrWhiteSpace(value))
                errors.Add($"/{field}: must not be empty");

        if (direction.Palette is not { } palette || !Hex().IsMatch(palette.Background ?? "") || !Hex().IsMatch(palette.Text ?? "") || !Hex().IsMatch(palette.Accent ?? ""))
            errors.Add("/palette: background, text and accent must be colors like #1A2B3C");
        else if (QualityRules.Contrast(palette.Text, palette.Background) < MinTextContrast)
            errors.Add($"/palette/text: contrast with the background is {QualityRules.Contrast(palette.Text, palette.Background):0.0}:1, it must be at least {MinTextContrast}:1");
        if (direction.Palette is { Accent: { } accent } && Hex().IsMatch(accent) && Saturation(accent) < MinAccentSaturation && !string.Equals(accent, brandAccent, StringComparison.OrdinalIgnoreCase))
            errors.Add($"/palette/accent: {accent} is grey; the accent must be a saturated color that draws the eye, taken from the brand or the product world");

        if (direction.Structure is { } structure && structure is not ("scenes" or "one-scene"))
            errors.Add($"/structure: \"{structure}\" must be \"scenes\" or \"one-scene\"");
        if (!Fonts.Contains(direction.Fonts?.Heading))
            errors.Add($"/fonts/heading: \"{direction.Fonts?.Heading}\" is not available, choose from: {string.Join(", ", Fonts)}");
        if (!Fonts.Contains(direction.Fonts?.Body))
            errors.Add($"/fonts/body: \"{direction.Fonts?.Body}\" is not available, choose from: {string.Join(", ", Fonts)}");

        var steps = script.Steps.Select(s => s.Id).ToList();
        var devices = direction.Devices ?? [];
        if (devices.Count is 0 or > MaxDevices)
            errors.Add($"/devices: choose 1–{MaxDevices} devices that strengthen the message, got {devices.Count}");
        for (var i = 0; i < devices.Count; i++)
        {
            if (!catalog.ContainsKey(devices[i].Id ?? ""))
                errors.Add($"/devices/{i}/id: \"{devices[i].Id}\" is not in the catalog, use one of: {string.Join(", ", catalog.Keys)}");
            if (string.IsNullOrWhiteSpace(devices[i].Purpose))
                errors.Add($"/devices/{i}/purpose: explain which meaning this device strengthens, or remove it");
            if (!steps.Contains(devices[i].Step))
                errors.Add($"/devices/{i}/step: \"{devices[i].Step}\" is not a script step, use one of: {string.Join(", ", steps)}");
        }

        var storyboard = direction.Storyboard ?? [];
        if (!storyboard.Select(f => f.StepId).SequenceEqual(steps))
            errors.Add($"/storyboard: must have one frame per script step in order: {string.Join(", ", steps)}");
        for (var i = 0; i < storyboard.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(storyboard[i].Frame))
                errors.Add($"/storyboard/{i}/frame: describe what is in the frame");
            if (string.IsNullOrWhiteSpace(storyboard[i].Transition))
                errors.Add($"/storyboard/{i}/transition: describe how this frame turns into the next one");
        }
        if (direction.Rhythm is not null)
            CheckBeats(storyboard, script, duration, errors);
        for (var i = 0; i < storyboard.Count; i++)
        {
            var events = storyboard[i].Events ?? [];
            for (var k = 0; k < events.Count; k++)
            {
                var path = $"/storyboard/{i}/events/{k}";
                if (storyboard[i] is { Start: { } from, End: { } to } && (events[k].At < from - TimeTolerance || events[k].At > to + TimeTolerance))
                    errors.Add($"{path}/at: {events[k].At} s is outside the beat {from}–{to} s; an event happens inside its own beat");
                if (!EventId().IsMatch(events[k].Id ?? ""))
                    errors.Add($"{path}/id: \"{events[k].Id}\" must be a kebab-case data-id such as \"copy-badge\"; the composer puts it on the element");
                if (events[k].Kind is not ("enter" or "exit" or "change" or "hold"))
                    errors.Add($"{path}/kind: \"{events[k].Kind}\" must be enter, exit, change or hold");
                if (string.IsNullOrWhiteSpace(events[k].Element) || string.IsNullOrWhiteSpace(events[k].Action))
                    errors.Add($"{path}: name the element and what happens to it");
            }
        }
        var texts = new List<(string Path, string? Text)> { ("/metaphor", direction.Metaphor), ("/motif", direction.Motif), ("/motion", direction.Motion), ("/signature", direction.Signature) };
        for (var i = 0; i < storyboard.Count; i++)
        {
            texts.AddRange([($"/storyboard/{i}/frame", storyboard[i].Frame), ($"/storyboard/{i}/transition", storyboard[i].Transition), ($"/storyboard/{i}/subject", storyboard[i].Subject), ($"/storyboard/{i}/layers", storyboard[i].Layers)]);
            texts.AddRange((storyboard[i].Elements ?? []).Select((e, k) => ($"/storyboard/{i}/elements/{k}", (string?)$"{e.What} {e.Verb}")));
            texts.AddRange((storyboard[i].Events ?? []).Select((e, k) => ($"/storyboard/{i}/events/{k}", (string?)$"{e.Element} {e.Action}")));
        }
        foreach (var (path, text) in texts)
            if (text is not null && Interface().Match(text) is { Success: true } match)
                errors.Add($"{path}: mentions \"{match.Value}\"; buttons, cursors and checkboxes invite a click, ad platforms reject them as clickbait; product cards, panels, screens and feeds are fine, but nothing that asks to be pressed");
        foreach (var (path, text) in texts)
            if (text is not null && Condition().Match(text) is { Success: true } match)
                errors.Add($"{path}: \"{match.Value}\" sets a condition outside the video; work only with the facts of the brief and the site, missing facts already wait for the user in the brief's missing list");
        return new(direction, errors);
    }

    static void CheckBeats(List<StoryboardFrame> beats, VideoScript script, int duration, List<string> errors)
    {
        for (var i = 0; i < beats.Count; i++)
        {
            var beat = beats[i];
            var start = i == 0 ? 0 : beats[i - 1].End;
            if (beat.Start is not { } s || start is not null && Math.Abs(s - start.Value) > TimeTolerance)
                errors.Add($"/storyboard/{i}/start: must be {(i == 0 ? "0" : "the end of the previous beat")}, got {beat.Start}");
            if (beat.End is not { } e || i == beats.Count - 1 && Math.Abs(e - duration) > TimeTolerance)
                errors.Add($"/storyboard/{i}/end: {(i == beats.Count - 1 ? $"the last beat must end at {duration}" : "must be set")}, got {beat.End}");
            else if (beat.Start is { } begin && e - begin < Needed(Words(script, beat.StepId)) - TimeTolerance)
                errors.Add($"/storyboard/{i}/end: a beat with {Words(script, beat.StepId)} words on screen lasts at least {Seconds(Needed(Words(script, beat.StepId)))} s to be read with a calm transition, got {Seconds(e - begin)} s; take time from a longer beat");
            if (string.IsNullOrWhiteSpace(beat.Subject))
                errors.Add($"/storyboard/{i}/subject: name the primary visual subject of this beat");
            else if (i > 0 && string.Equals(beat.Subject.Trim(), beats[i - 1].Subject?.Trim(), StringComparison.OrdinalIgnoreCase))
                errors.Add($"/storyboard/{i}/subject: \"{beat.Subject}\" repeats the previous beat; each beat needs its own primary visual subject");
            if (!Scales.Contains(beat.Scale))
                errors.Add($"/storyboard/{i}/scale: \"{beat.Scale}\" is not known, choose how large the main subject is for the tone: {string.Join(", ", Scales)}");
            if (string.IsNullOrWhiteSpace(beat.Layers))
                errors.Add($"/storyboard/{i}/layers: describe the background, main and accent layers");
            var elements = beat.Elements ?? [];
            if (beat.Events is not null && beat.Events.Count < MinElements)
                errors.Add($"/storyboard/{i}/events: list at least {MinElements} timed events of this beat: what appears, changes or leaves and when, got {beat.Events.Count}");
            else if (beat.Events is null && elements.Count < MinElements)
                errors.Add($"/storyboard/{i}/elements: list at least {MinElements} elements with their motion verbs, got {elements.Count}");
            for (var k = 0; k < elements.Count; k++)
                if (string.IsNullOrWhiteSpace(elements[k].Verb))
                    errors.Add($"/storyboard/{i}/elements/{k}/verb: name how \"{elements[k].What}\" moves: slams, slides, draws, counts, breathes");
            if (!Transitions.Contains(beat.TransitionType))
                errors.Add($"/storyboard/{i}/transitionType: \"{beat.TransitionType}\" is not known, use one of: {string.Join(", ", Transitions)}");
        }
        var handoffs = beats.Take(beats.Count - 1).Select(b => b.TransitionType).ToList();
        if (handoffs.Count >= 2 && handoffs.Distinct().Count() == 1)
            errors.Add($"/storyboard: every transition is {handoffs[0]}; vary transitions by meaning");
    }

    static int Words(VideoScript script, string stepId) => QualityRules.Words(script.Steps.FirstOrDefault(s => s.Id == stepId)?.ScreenText);

    static string Seconds(double value) => value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    static string WordForm(int n) => (n % 10, n % 100) switch
    {
        (1, not 11) => "слово",
        (2 or 3 or 4, not (12 or 13 or 14)) => "слова",
        _ => "слов",
    };

    static double Needed(int words) => QualityRules.BeatSeconds(words);

    static double Saturation(string hex)
    {
        var channels = new[] { 1, 3, 5 }.Select(i => Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0).ToArray();
        var (max, min) = (channels.Max(), channels.Min());
        var lightness = (max + min) / 2;
        return max == min ? 0 : (max - min) / (1 - Math.Abs(2 * lightness - 1));
    }

    [GeneratedRegex(@"(?i)(кнопк\w*|курсор\w*|чекбокс\w*)")]
    private static partial Regex Interface();

    [GeneratedRegex(@"(?i)(уточнить|уточните|согласовать|согласуйте|не допуска\w*|до получения|перед производством|перед публикацией)")]
    private static partial Regex Condition();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex EventId();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Hex();
}
