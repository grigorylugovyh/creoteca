using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record DirectionPalette(string Background, string Text, string Accent, List<string>? Extra = null);

public sealed record DirectionFonts(string Heading, string Body, string? Figure = null);

public sealed record DirectionDevice(string Id, string Purpose, string Step);

public sealed record BeatElement(string What, string Verb);

public sealed record BeatEvent(double At, string Id, string Element, string Action, string Kind);

public sealed record PlanBox(double X, double Y, double W, double H);

public sealed record PlanMove(double At, string How, double Duration, double? Dx = null, double? Dy = null, double? Scale = null);

public sealed record PlanChange(double At, string What, PlanBox? Box = null, double? Duration = null);

public sealed record PlanGap(double From, double To);

public sealed record PlanElement(string Id, string What, string Purpose, string? Place, PlanMove Enter, PlanMove? Exit = null, List<PlanChange>? Changes = null, string? Text = null, string? Highlights = null,
    PlanBox? Box = null, string? Role = null, string? Font = null, double? FontSize = null, int? MaxLines = null, int? Layer = null, List<PlanGap>? Gaps = null, bool? Bleed = null, string? AttachTo = null);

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
    string? Structure = null,
    List<PlanElement>? Elements = null,
    string? Layout = null);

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
    public const int MaxOutputTokens = 64000;
    const double MinTextContrast = 4.5;
    const double TimeTolerance = 0.05;
    public const double MinHookSeconds = 2;
    public const double MaxHookSeconds = 3;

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
        if (direction.Elements is { Count: > 0 } registry)
        {
            lines.Add("Элементы:");
            var end = direction.Storyboard?.LastOrDefault()?.End ?? 0;
            foreach (var e in registry.OrderBy(e => e.Enter.At))
            {
                var parts = new List<string> { $"вход: {e.Enter.How}{(e.Enter.Duration > 0 ? $" {Seconds(e.Enter.Duration)} с" : "")}" };
                parts.AddRange((e.Changes ?? []).Select(c => $"{Seconds(c.At)} {c.What}"));
                if (e.Exit is { } exit)
                    parts.Add($"уход: {exit.How} {Seconds(exit.Duration)} с");
                lines.Add($"  {Seconds(e.Enter.At)}–{Seconds(e.Exit?.At ?? end)}  #{e.Id}  {e.What}{(e.Text is { } text ? $" «{text}»" : "")}{(e.Highlights is { } target ? $" → #{target}" : "")} — {e.Purpose}{(e.Place is { Length: > 0 } place ? $" · {place}" : "")}{(e.Box is { } b ? $" [{N(b.X)},{N(b.Y)} {N(b.W)}×{N(b.H)} L{e.Layer}{(e.FontSize is { } f ? $" {N(f)}px×{e.MaxLines}" : "")}]" : "")} · {string.Join(" · ", parts)}");
            }
        }
        return string.Join("\n", lines);
    }

    public async Task<StageResult<CreativeDirection>> RunAsync(SiteFacts facts, Brief brief, VideoScript script, string format, string sourceRunId, string model, PromptTemplate? prompt = null, int duration = 15, string? wishes = null, HeroObject? hero = null, string? adFormat = null, Creoteca.Render.Capture.RenderTarget? target = null, string? judgeModel = null, string? reviewModel = null)
    {
        prompt ??= prompts.Latest("direction", "default");
        var devices = prompts.Latest("shared", "devices").Body;
        var catalog = DeviceCatalog.Parse(devices);
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief with { Contacts = null }, PromptJson.Options),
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
                ["assets"] = JsonSerializer.Serialize(facts.Assets.Where(x => x.Role != "logo").Select(x => new { x.Id, x.Kind, x.Description, x.Alt, x.Width, x.Height, x.Risk }), PromptJson.Options),
                ["schema"] = prompt.Format == "json-text" ? JsonSerializer.Serialize(Schemas.Load(prompt.SchemaOr("direction"))) : "",
                ["frame"] = target is null ? format : $"{target.Width}×{target.Height}",
                ["safe"] = target is null ? "площадки" : Creoteca.Render.Validation.HardRules.SafeZone(target),
                ["rules"] = Creoteca.Render.Validation.HardRules.Text(Rules(target, duration)),
                ["minFont"] = Px(40.0 * (target?.Width ?? 1080) / 1080),
                ["minKicker"] = Px(28.0 * (target?.Width ?? 1080) / 1080),
                ["minOffer"] = Px(44.0 * (target?.Width ?? 1080) / 1080),
                ["lineHeight"] = PlanGeometry.LineHeight.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["adFormat"] = adFormat is null ? "не задан" : DeviceCatalog.Sections(prompts.Latest("shared", "formats").Body, [adFormat]),
                ["logo"] = facts.Assets.FirstOrDefault(a => a.Id == facts.LogoAssetId) is { } logo ? $"{logo.Id}, {logo.Width}×{logo.Height} px{(logo.Description is { } d ? $": {d}" : "")}; рамка не шире {MaxLogoScale * (logo.Width ?? 0)} px, иначе логотип будет мыльным" : "нет",
                ["contacts"] = Contacts(brief) is { Count: > 0 } contacts ? string.Join("\n", contacts.Select(c => $"- {c}")) : "нет",
                ["figures"] = facts.Figures is { Count: > 0 } figures ? string.Join("\n", figures.Select(f => $"- {f.Shown} — {f.Caption}{(f.InferredUnit ? " (единица выведена из контекста страницы)" : "")}")) : "нет",
                ["numbers"] = string.Join("\n", Numbers(brief, script).Select(n => $"- {n}")),
                ["hero"] = hero is null ? "не задан: выбери сам один предмет, который несёт сюжет" : $"{hero.Object}: {string.Join(" → ", hero.States)}",
            },
            model,
            new { sourceRun = sourceRunId, format, duration, script, brief, facts, wishes, hero, adFormat, target },
            prompts.Latest("shared", "fix"),
            Temperature: 0.9,
            Schema: prompt.Format == "json-text" ? null : Schemas.Load(prompt.SchemaOr("direction")),
            JsonMode: prompt.Format == "json-text",
            MaxOutputTokens: MaxOutputTokens);
        var attempt = 0;
        return await runner.RunAsync(call, async (run, reply) =>
        {
            attempt++;
            var (check, reviewable) = await Verify(run, reply);
            if (check.Errors.Count > 0 || !reviewable || reviewModel is null)
                return check;
            var sheet = await PlanWireframe.SheetAsync(check.Value!, facts, target!, Path.Combine(run.Directory, "wireframe"));
            File.WriteAllBytes(Path.Combine(run.Directory, "wireframe.png"), sheet);
            var review = await new PlanReviewStage(runner, prompts).RunAsync(sheet, ShotList(check.Value!, script), target!, sourceRunId, reviewModel);
            if (review.Value is not { } verdict)
                return check;
            return check with { Notes = [.. check.Notes ?? [], $"wireframe review {verdict.Score}/5: {verdict.Comment}", .. verdict.Fixes.Select(f => $"{f.Target}: {f.Problem} → {f.Fix}")] };
        });

        async Task<(StageCheck<CreativeDirection> Check, bool Reviewable)> Verify(Creoteca.Generation.Runs.RunStore.RunWriter run, string reply)
        {
            var check = Check(reply, script, catalog, duration, adFormat is not null);
            if (check.Errors.Count == 0 && check.Value!.Elements is { } planned && FigureErrors(planned, facts.Figures ?? []).Concat(FinaleErrors(planned, facts, brief, duration)).ToList() is { Count: > 0 } contentErrors)
                return (check with { Errors = contentErrors }, false);
            if (check.Errors.Count == 0 && check.Value!.Elements is { } typed && facts.Figures is { Count: > 0 } siteFigures)
            {
                var shownFigures = siteFigures.Select(f => Verbatim.Normalize(f.Shown)).ToHashSet();
                check = check with { Value = check.Value with { Fonts = check.Value.Fonts with { Figure = check.Value.Fonts.Figure ?? DefaultFigureFont }, Elements = [.. typed.Select(e => e.Text is { } t && shownFigures.Contains(Verbatim.Normalize(t)) ? e with { Font = "figure" } : e)] } };
            }
            if (check.Errors.Count > 0 || target is null || check.Value!.Elements is not { } elements)
                return (check, false);
            if (check.Value.Layout is { Length: > 0 } layout)
                return await Adaptive(run, check, layout, target);
            if (prompt.SchemaOr("direction") == "direction-beats-v9" && !PlanGeometry.Placed(elements))
                return (check with { Errors = [Fail("plan.box", "/layout: write the layout CSS that places every element in each step where it is on screen")] }, false);
            if (prompt.Format == "json-text" && !PlanGeometry.Placed(elements))
                return (check with { Errors = [.. elements.Select((e, k) => (e, k)).Where(x => x.e.Box is null).Select(x => Fail("plan.box", $"/elements/{x.k}/box: give the box x, y, w, h of #{x.e.Id} in px"))] }, false);
            if (!PlanGeometry.Placed(elements))
                return (check, false);
            var repairs = new List<string>();
            elements = PlanGeometry.Repair(elements, target, repairs);
            var specs = PlanGeometry.Specs(elements, check.Value.Fonts);
            var layouts = new Dictionary<int, Creoteca.Render.Capture.TextLayout>();
            if (specs.Count > 0)
            {
                await using var session = await Creoteca.Render.Capture.PlayerSession.OpenCompositionAsync(new Creoteca.Render.Model.Composition(target.Format, target.Duration, "", "", "Creative.timeline(() => {});"), run.Directory, target);
                var measured = await session.TextLayoutAsync([.. specs.Select(s => s.Spec)]);
                for (var i = 0; i < specs.Count; i++)
                    layouts[specs[i].Index] = measured[i];
                var smaller = specs.Where(x => !PlanGeometry.Fits(elements[x.Index], layouts[x.Index]))
                    .SelectMany(x => SmallerFonts(elements[x.Index], target).Select(size => (x.Index, Size: size, Spec: x.Spec with { Size = size }))).ToList();
                if (smaller.Count > 0)
                {
                    var tried = await session.TextLayoutAsync([.. smaller.Select(x => x.Spec)]);
                    foreach (var group in smaller.Select((x, i) => (x.Index, x.Size, Layout: tried[i])).GroupBy(x => x.Index))
                        if (group.FirstOrDefault(x => PlanGeometry.Fits(elements[x.Index], x.Layout)) is { Layout: not null } fit)
                        {
                            repairs.Add($"#{elements[fit.Index].Id}: font {elements[fit.Index].FontSize} px → {fit.Size} px to fit its box");
                            elements[fit.Index] = elements[fit.Index] with { FontSize = fit.Size };
                            layouts[fit.Index] = fit.Layout;
                        }
                }
            }
            if (repairs.Count > 0)
                File.WriteAllText(Path.Combine(run.Directory, $"repairs-{attempt}.txt"), string.Join("\n", repairs));
            check = check with { Value = check.Value with { Elements = elements } };
            var errors = PlanGeometry.Check(elements, target, duration, layouts);
            if (errors.Count > 0)
                return (check with { Errors = errors }, false);
            return (await Claims(check, elements), true);
        }

        async Task<StageCheck<CreativeDirection>> Claims(StageCheck<CreativeDirection> check, IReadOnlyList<PlanElement> elements)
        {
            var lines = script.Steps.Select(s => Verbatim.Normalize(s.ScreenText ?? "")).ToList();
            var contacts = Contacts(brief).Select(Verbatim.Normalize).ToList();
            var claims = elements.Select((e, k) => (e, k)).Where(x => x.e.Text is { } text && !lines.Any(l => l.Contains(Verbatim.Normalize(text))) && !contacts.Contains(Verbatim.Normalize(text))).ToList();
            if (claims.Count == 0)
                return check;
            var failures = await new ClaimCheck(runner, prompts).FailuresAsync(new VideoScript("plan", [.. claims.Select(x => new ScriptStep(x.e.Id, "claim", x.e.Text!, "", [], null, 0, ""))]), FactCheck.FactsText(facts), BriefStage.SourceText(facts), judgeModel ?? model);
            return failures.Count == 0 ? check : check with { Notes = [.. check.Notes ?? [], .. failures.Select(f => $"/elements/{claims[f.Index].k}/text: \"{f.Step.ScreenText}\" — {f.Claim.Reason}")] };
        }

        async Task<(StageCheck<CreativeDirection> Check, bool Reviewable)> Adaptive(Creoteca.Generation.Runs.RunStore.RunWriter run, StageCheck<CreativeDirection> check, string layout, Creoteca.Render.Capture.RenderTarget main)
        {
            var errors = AdaptivePlan.CssErrors(layout);
            if (errors.Count > 0)
                return (check with { Errors = errors }, false);
            var laidOut = new List<(Creoteca.Render.Capture.RenderTarget Format, CreativeDirection Plan)>();
            var fills = new List<string>();
            foreach (var format in Formats(main))
            {
                await using var session = await Creoteca.Render.Capture.PlayerSession.OpenCompositionAsync(new Creoteca.Render.Model.Composition(format.Format, format.Duration, "", "", "Creative.timeline(() => {});"), run.Directory, format);
                var (placed, placeErrors, geometry) = await AdaptivePlan.PlaceAsync(session, check.Value!, format);
                fills.AddRange(AdaptivePlan.Fill(check.Value!, format, geometry).Where(f => f.Fill < AdaptivePlan.MinFill).Select(f => $"[{format.Format}] {f.Step} fills {Math.Round(f.Fill * 100)}% of the safe zone: the frame looks empty; make the main text and subject larger or spread the step over the zone"));
                errors.AddRange(placeErrors);
                if (placeErrors.Count > 0)
                    continue;
                var repaired = PlanGeometry.Repair(placed.Elements!, format, []);
                errors.AddRange(PlanGeometry.Check(repaired, format, duration, new Dictionary<int, Creoteca.Render.Capture.TextLayout>()).Select(e => $"[{format.Format}] {e}"));
                File.WriteAllText(Path.Combine(run.Directory, $"plan-{format.Format}.json"), JsonSerializer.Serialize(placed with { Elements = repaired }, PromptJson.Options));
                laidOut.Add((format, placed with { Elements = repaired }));
            }
            if (errors.Count > 0)
                return (check with { Errors = errors }, false);
            check = await Claims(check, check.Value!.Elements!);
            if (fills.Count > 0)
                check = check with { Notes = [.. check.Notes ?? [], .. fills] };
            foreach (var (format, plan) in laidOut)
            {
                var sheet = await PlanWireframe.SheetAsync(plan, facts, format, Path.Combine(run.Directory, $"wireframe-{format.Format}"));
                File.WriteAllBytes(Path.Combine(run.Directory, $"wireframe-{format.Format}.png"), sheet);
                if (reviewModel is null)
                    continue;
                var review = await new PlanReviewStage(runner, prompts).RunAsync(sheet, ShotList(plan, script), format, sourceRunId, reviewModel);
                if (review.Value is { } verdict)
                    check = check with { Notes = [.. check.Notes ?? [], $"[{format.Format}] wireframe review {verdict.Score}/5: {verdict.Comment}", .. verdict.Fixes.Select(f => $"[{format.Format}] {f.Target}: {f.Problem} → {f.Fix}")] };
            }
            return (check, false);
        }
    }

    static StageCheck<CreativeDirection> Check(string reply, VideoScript script, IReadOnlyDictionary<string, string> catalog, int duration, bool hookScene)
    {
        var parsed = JsonReply.Parse<CreativeDirection>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var direction = parsed.Value!;
        var errors = new List<string>();
        var notes = new List<string>();
        foreach (var (field, value) in new[] { ("metaphor", direction.Metaphor), ("motif", direction.Motif), ("motion", direction.Motion), ("signature", direction.Signature) })
            if (string.IsNullOrWhiteSpace(value))
                errors.Add(Fail("plan.fields", $"/{field}: must not be empty"));

        if (direction.Palette is not { } palette || !Hex().IsMatch(palette.Background ?? "") || !Hex().IsMatch(palette.Text ?? "") || !Hex().IsMatch(palette.Accent ?? ""))
            errors.Add(Fail("plan.palette", "/palette: background, text and accent must be colors like #1A2B3C"));
        else if (QualityRules.Contrast(palette.Text, palette.Background) < MinTextContrast)
            errors.Add(Fail("plan.palette", $"/palette/text: contrast with the background is {QualityRules.Contrast(palette.Text, palette.Background):0.0}:1, it must be at least {MinTextContrast}:1"));

        if (direction.Structure is { } structure && structure is not ("scenes" or "one-scene"))
            errors.Add(Fail("plan.structure", $"/structure: \"{structure}\" must be \"scenes\" or \"one-scene\""));
        if (!Fonts.Contains(direction.Fonts?.Heading))
            errors.Add(Fail("plan.fonts", $"/fonts/heading: \"{direction.Fonts?.Heading}\" is not available, choose from: {string.Join(", ", Fonts)}"));
        if (!Fonts.Contains(direction.Fonts?.Body))
            errors.Add(Fail("plan.fonts", $"/fonts/body: \"{direction.Fonts?.Body}\" is not available, choose from: {string.Join(", ", Fonts)}"));
        if (direction.Fonts?.Figure is { } figureFont && !Fonts.Contains(figureFont))
            errors.Add(Fail("plan.fonts", $"/fonts/figure: \"{figureFont}\" is not available, choose from: {string.Join(", ", Fonts)}"));

        var steps = script.Steps.Select(s => s.Id).ToList();
        var devices = direction.Devices ?? [];
        if (devices.Count is 0 or > MaxDevices)
            errors.Add(Fail("plan.devices", $"/devices: choose 1–{MaxDevices} devices that strengthen the message, got {devices.Count}"));
        for (var i = 0; i < devices.Count; i++)
        {
            if (!catalog.ContainsKey(devices[i].Id ?? ""))
                errors.Add(Fail("plan.devices", $"/devices/{i}/id: \"{devices[i].Id}\" is not in the catalog, use one of: {string.Join(", ", catalog.Keys)}"));
            if (!steps.Contains(devices[i].Step))
                errors.Add(Fail("plan.devices", $"/devices/{i}/step: \"{devices[i].Step}\" is not a script step, use one of: {string.Join(", ", steps)}"));
        }

        var storyboard = direction.Storyboard ?? [];
        if (!storyboard.Select(f => f.StepId).SequenceEqual(steps))
            errors.Add(Fail("plan.storyboard", $"/storyboard: must have one frame per script step in order: {string.Join(", ", steps)}"));
        for (var i = 0; i < storyboard.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(storyboard[i].Frame))
                errors.Add(Fail("plan.storyboard", $"/storyboard/{i}/frame: describe what is in the frame"));
            if (string.IsNullOrWhiteSpace(storyboard[i].Transition))
                errors.Add(Fail("plan.storyboard", $"/storyboard/{i}/transition: describe how this frame turns into the next one"));
        }
        if (direction.Rhythm is not null)
            CheckBeats(storyboard, duration, errors);
        if (hookScene && storyboard.Count > 1 && storyboard[0].End is not (>= MinHookSeconds - TimeTolerance and <= MaxHookSeconds + TimeTolerance))
            errors.Add(Fail("plan.hook", $"/storyboard/0/end: the first beat is the hook scene, it ends between {MinHookSeconds} and {MaxHookSeconds} s, got {storyboard[0].End}"));
        if (direction.Elements is { } registry)
            CheckRegistry(registry, script, storyboard, duration, errors, notes);
        for (var i = 0; i < storyboard.Count; i++)
        {
            var events = storyboard[i].Events ?? [];
            for (var k = 0; k < events.Count; k++)
            {
                var path = $"/storyboard/{i}/events/{k}";
                if (storyboard[i] is { Start: { } from, End: { } to } && (events[k].At < from - TimeTolerance || events[k].At > to + TimeTolerance))
                    errors.Add(Fail("plan.storyboard", $"{path}/at: {events[k].At} s is outside the beat {from}–{to} s; an event happens inside its own beat"));
                if (!EventId().IsMatch(events[k].Id ?? ""))
                    errors.Add(Fail("plan.ids", $"{path}/id: \"{events[k].Id}\" must be a kebab-case data-id such as \"copy-badge\"; the composer puts it on the element"));
                if (events[k].Kind is not ("enter" or "exit" or "change" or "hold"))
                    errors.Add(Fail("plan.storyboard", $"{path}/kind: \"{events[k].Kind}\" must be enter, exit, change or hold"));
                if (string.IsNullOrWhiteSpace(events[k].Element) || string.IsNullOrWhiteSpace(events[k].Action))
                    errors.Add(Fail("plan.storyboard", $"{path}: name the element and what happens to it"));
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
                errors.Add(Fail("plan.clickbait", $"{path}: mentions \"{match.Value}\"; buttons, cursors and arrows invite a click, ad platforms reject them as clickbait; product cards, panels, screens and feeds are fine, but nothing that asks to be pressed"));
        foreach (var (path, text) in texts)
            if (text is not null && Condition().Matches(text).FirstOrDefault(m => !script.Steps.Any(st => (st.ScreenText ?? "").Contains(m.Value, StringComparison.OrdinalIgnoreCase))) is { } match)
                notes.Add($"{path}: \"{match.Value}\" sets a condition outside the video");
        return new(direction, errors, null, notes);
    }

    static void CheckRegistry(List<PlanElement> elements, VideoScript script, List<StoryboardFrame> beats, int duration, List<string> errors, List<string> notes)
    {
        var ids = elements.Select(e => e.Id).ToList();
        double Gone(PlanElement e) => e.Exit?.At ?? duration;
        for (var k = 0; k < elements.Count; k++)
        {
            var e = elements[k];
            var path = $"/elements/{k}";
            if (!EventId().IsMatch(e.Id ?? "") || ids.Take(k).Contains(e.Id))
                errors.Add(Fail("plan.ids", $"{path}/id: \"{e.Id}\" must be a unique kebab-case data-id such as \"copy-badge\""));
            foreach (var (field, value) in new[] { ("what", e.What) })
                if (string.IsNullOrWhiteSpace(value))
                    errors.Add(Fail("plan.fields", $"{path}/{field}: must not be empty"));
            if (e.Enter is null || e.Enter.At < -TimeTolerance || e.Enter.At > duration)
                errors.Add(Fail("plan.timing", $"{path}/enter: give the second it enters, how and for how long, within 0–{duration} s"));
            else if (e.Exit is { } exit && exit.At <= e.Enter.At)
                errors.Add(Fail("plan.timing", $"{path}/exit: it leaves at {exit.At} s, before it enters at {e.Enter.At} s"));
            foreach (var change in e.Changes ?? [])
                if (e.Enter is not null && (change.At < e.Enter.At || change.At > Gone(e)))
                    errors.Add(Fail("plan.timing", $"{path}/changes: the change at {change.At} s is outside the time the element is on screen"));
        }

        foreach (var beat in beats.Where(b => b is { Start: not null, End: not null }))
        {
            var line = script.Steps.FirstOrDefault(st => st.Id == beat.StepId)?.ScreenText ?? "";
            var shown = Words(string.Join(" ", elements.Where(e => e.Text is not null && e.Enter is not null && e.Enter.At < beat.End && Gone(e) > beat.Start).Select(e => e.Text)));
            var missing = Words(line).Where(w => !shown.Contains(w)).ToList();
            if (missing.Count > 0)
                notes.Add($"/elements: during {beat.StepId} the script line \"{line}\" is not on screen word for word, missing: {string.Join(", ", missing)}");
        }
    }

    static HashSet<string> Words(string text) =>
        [.. Verbatim.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('?', '!', ',', '.', ':', '«', '»', '"', '—', '·')).Where(w => w.Any(char.IsLetterOrDigit))];

    static void CheckBeats(List<StoryboardFrame> beats, int duration, List<string> errors)
    {
        for (var i = 0; i < beats.Count; i++)
        {
            var beat = beats[i];
            var start = i == 0 ? 0 : beats[i - 1].End;
            if (beat.Start is not { } s || start is not null && Math.Abs(s - start.Value) > TimeTolerance)
                errors.Add(Fail("plan.storyboard", $"/storyboard/{i}/start: must be {(i == 0 ? "0" : "the end of the previous beat")}, got {beat.Start}"));
            if (beat.End is not { } e || i == beats.Count - 1 && Math.Abs(e - duration) > TimeTolerance)
                errors.Add(Fail("plan.storyboard", $"/storyboard/{i}/end: {(i == beats.Count - 1 ? $"the last beat must end at {duration}" : "must be set")}, got {beat.End}"));
        }
    }

    static int Words(VideoScript script, string stepId) => QualityRules.Words(script.Steps.FirstOrDefault(s => s.Id == stepId)?.ScreenText);

    public static List<Creoteca.Render.Capture.RenderTarget> Formats(Creoteca.Render.Capture.RenderTarget main)
    {
        var other = main.Width >= 0.9 * main.Height ? "9x16" : "1x1";
        var resolved = Creoteca.Render.Platforms.RenderTargets.Resolve(new Creoteca.Render.Model.Targets([main.Platform], [other], [main.Duration]), Creoteca.Render.Platforms.PlatformProfiles.Default).Targets;
        return [main, .. resolved.Where(t => t.Format != main.Format)];
    }

    static string Fail(string code, string message) => message;

    public const string DefaultFigureFont = "Unbounded";
    const double MaxLogoScale = 2;
    const double FinaleSeconds = 2;

    static List<string> Contacts(Brief brief) =>
        brief.Contacts is { } c ? [.. new[] { c.Site, c.Phones.FirstOrDefault() }.OfType<string>()] : [];

    static List<string> FinaleErrors(IReadOnlyList<PlanElement> elements, SiteFacts facts, Brief brief, int duration)
    {
        var errors = new List<string>();
        bool AtTheEnd(PlanElement e) => e.Enter.At <= duration - FinaleSeconds && (e.Exit is null || e.Exit.At >= duration - 0.05) && !(e.Gaps ?? []).Any(g => g.To > duration - FinaleSeconds);
        if (facts.Assets.FirstOrDefault(a => a.Id == facts.LogoAssetId) is { } logo)
        {
            var mark = new Regex($@"\b{Regex.Escape(logo.Id)}\b");
            var shown = elements.Select((e, k) => (e, k)).Where(x => mark.IsMatch($"{x.e.What} {x.e.Place}")).ToList();
            if (!shown.Any(x => AtTheEnd(x.e)))
                errors.Add(Fail("plan.finale", $"/elements: the site has a logo {logo.Id} ({logo.Width}×{logo.Height} px); show it in the last {FinaleSeconds} s as its own element whose what names {logo.Id}"));
            foreach (var (e, k) in shown.Where(x => logo.Width is > 0 && x.e.Box is { } box && box.W > MaxLogoScale * logo.Width + 1))
                errors.Add(Fail("plan.logo", $"/elements/{k}/box: logo {logo.Id} is {logo.Width} px wide, a {e.Box!.W} px box blurs it; keep the box at most {MaxLogoScale * logo.Width} px wide"));
        }
        var shownAtEnd = elements.Where(AtTheEnd).Select(e => Verbatim.Normalize(e.Text ?? "")).ToList();
        foreach (var contact in Contacts(brief).Where(c => !shownAtEnd.Any(t => t.Contains(Verbatim.Normalize(c)))))
            errors.Add(Fail("plan.finale", $"/elements: show \"{contact}\" in the last {FinaleSeconds} s as an element with role contact, text exactly \"{contact}\""));
        var others = (brief.Contacts?.All ?? []).Except(Contacts(brief)).ToList();
        for (var k = 0; k < elements.Count; k++)
            if (elements[k].Text is { } text && others.FirstOrDefault(o => Verbatim.Normalize(text).Contains(Verbatim.Normalize(o))) is { } other)
                errors.Add(Fail("plan.finale", $"/elements/{k}/text: \"{other}\" is not shown in the ad; show only {string.Join(" and ", Contacts(brief))}"));
        return errors;
    }

    static List<string> FigureErrors(IReadOnlyList<PlanElement> elements, IReadOnlyList<SiteFigure> figures)
    {
        var errors = new List<string>();
        if (figures.Count == 0)
            return errors;
        for (var k = 0; k < elements.Count; k++)
        {
            if (elements[k].Text is not { } text || elements[k].Role == "contact")
                continue;
            var numbers = Verbatim.Numbers(text);
            var figure = figures.FirstOrDefault(f => Verbatim.Numbers(f.Text) is { Count: > 0 } own && own.All(numbers.Contains));
            if (figure is not null && Verbatim.Normalize(text) != Verbatim.Normalize(figure.Shown))
                errors.Add(Fail("plan.figure", $"/elements/{k}/text: \"{text}\" holds the figure \"{figure.Shown}\"; show the figure alone as \"{figure.Shown}\" and put its words in a separate element next to it"));
            else if (figure is null && numbers.Count > 0 && FigureUnit().IsMatch(text))
                errors.Add(Fail("plan.figure", $"/elements/{k}/text: \"{text}\" shows a price or percent that is not among the site figures; use one of: {string.Join(", ", figures.Select(f => f.Shown))}"));
        }
        return errors;
    }

    public static IReadOnlyList<Creoteca.Render.Validation.HardRule> Rules(Creoteca.Render.Capture.RenderTarget? target, int duration) =>
    [
        new("plan.fields", "metaphor, motif, motion и signature заполнены; у каждого элемента заполнено what"),
        new("plan.palette", $"palette: background, text и accent — цвета вида #1A2B3C; контраст text с background не меньше {MinTextContrast.ToString(System.Globalization.CultureInfo.InvariantCulture)}:1"),
        new("plan.structure", "structure — scenes или one-scene"),
        new("plan.fonts", $"fonts.heading и fonts.body — только из списка: {string.Join(", ", Fonts)}"),
        new("plan.devices", $"devices: от 1 до {MaxDevices} приёмов, id — только из каталога, step — id шага сценария"),
        new("plan.storyboard", $"storyboard: по одному шагу на каждый шаг сценария в том же порядке, у каждого описаны frame и transition; первый start = 0, каждый следующий start = end прошлого, последний end = {duration}"),
        new("plan.hook", $"если у идеи есть формат, первый шаг — сцена-хук: его end от {MinHookSeconds} до {MaxHookSeconds} с"),
        new("plan.clickbait", "нигде в плане нет кнопок, курсоров и стрелок: они зовут нажать, площадки отклоняют такие ролики; карточки, панели, экраны и ленты допустимы"),
        new("plan.ids", "id элемента — уникальный kebab-case, например copy-badge"),
        new("plan.timing", $"enter.at от 0 до {duration} с; exit.at позже enter.at; changes — только пока элемент в кадре"),
        new("plan.finale", $"последние {FinaleSeconds} с видны логотип сайта, если он есть, — отдельный элемент, what называет его id, — и каждый контакт из списка (сайт и телефон, если они есть): элемент с role contact, текст ровно как в списке; других контактов в ролике нет"),
        new("plan.logo", $"рамка логотипа не шире {MaxLogoScale} его ширины в пикселях: крупнее он мыльный"),
        new("plan.figure", "цена, сумма, процент и диапазон — отдельный элемент, text ровно как в списке фигур сайта, с единицей; пояснение — отдельным элементом; других цен и процентов в кадре нет"),
        new("plan.box", "у каждого элемента есть место в кадре: в адаптивном плане — слот в вёрстке layout в каждом шаге, где он виден"),
        new("plan.layout", "вёрстка layout — CSS в долях кадра (cqw, cqh, %, em); px только для обводок до 8px; position не задаётся; текст помещается в maxLines в каждом формате"),
        .. target is null ? [] : Creoteca.Render.Validation.HardRules.Plan(target),
    ];

    static IEnumerable<string> Numbers(Brief brief, VideoScript script)
    {
        var strings = new List<string>();
        void Walk(System.Text.Json.Nodes.JsonNode? node)
        {
            if (node is System.Text.Json.Nodes.JsonObject o)
                foreach (var (_, child) in o) Walk(child);
            else if (node is System.Text.Json.Nodes.JsonArray a)
                foreach (var child in a) Walk(child);
            else if (node is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var text))
                strings.Add(text);
        }
        Walk(JsonSerializer.SerializeToNode(brief with { Contacts = null }, PromptJson.Options));
        return script.Steps.Select(s => s.ScreenText ?? "").Concat(strings).Where(t => t.Any(char.IsDigit)).Select(t => t.Trim()).Distinct();
    }

    static IEnumerable<double> SmallerFonts(PlanElement e, Creoteca.Render.Capture.RenderTarget target)
    {
        var minimum = Math.Ceiling(PlanGeometry.MinimumFont(e, target));
        for (var size = Math.Floor(e.FontSize!.Value) - 2; size > minimum; size -= 2)
            yield return size;
        yield return minimum;
    }

    static string Px(double value) => Math.Round(value).ToString(System.Globalization.CultureInfo.InvariantCulture);

    static string Seconds(double value) => value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    static string WordForm(int n) => (n % 10, n % 100) switch
    {
        (1, not 11) => "слово",
        (2 or 3 or 4, not (12 or 13 or 14)) => "слова",
        _ => "слов",
    };

    static double Needed(int words) => QualityRules.BeatSeconds(words);

    [GeneratedRegex(@"(?i)(кнопк\w*|курсор\w*|стрелк\w*|стрелочк\w*)")]
    private static partial Regex Interface();

    [GeneratedRegex(@"(?i)(уточнить|уточните|согласовать|согласуйте|не допуска\w*|до получения|перед производством|перед публикацией)")]
    private static partial Regex Condition();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex EventId();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Hex();

    [GeneratedRegex(@"(₽|%|руб|\$|€|£|¥)", RegexOptions.IgnoreCase)]
    private static partial Regex FigureUnit();
}
