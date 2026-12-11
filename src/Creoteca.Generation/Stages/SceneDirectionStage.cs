using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Render.Capture;
using Creoteca.Render.Dictionaries;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public sealed class SceneDirectionStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "SceneDirection";
    public const string ModelKey = DirectionStage.StageName;
    public const string Project = "project";
    static readonly string[] CodeOnly = ["tape", "timer", "speed-streak"];
    const string CountUp = "numberCountUp";
    static readonly string[] Shared = ["plan.fields", "plan.palette", "plan.fonts", "plan.devices", "plan.clickbait", "plan.finale", "plan.logo", "plan.figure", "plan.layout"];

    public static IReadOnlyList<HardRule> Rules(RenderTarget target) =>
    [
        .. DirectionStage.Rules(target, (int)SceneChecks.LongSeconds).Where(r => r.Code is not ("text.overlap" or "text.covered") && (Shared.Contains(r.Code) || r.Code.StartsWith("layout.") || !r.Code.StartsWith("plan."))),
        new("scenes.asset", "asset — id фото или логотипа сайта из списка; финал — сцена poster: логотип и контакты стоят в ней"),
        new("scenes.over", "видимая надпись не пересекается ни с другой надписью, ни с фото, графикой или блоком с фоном — на любом слое, выше или ниже; можно только с фоном bleed, со своей меткой или своим предметом через attachTo и с картинкой, на которую надпись поставлена намеренно полем on, и на собственной непрозрачной плашке; надпись на графике код сам ставит на плашку, а фото слоя .canvas — уводит в поток надписей"),
        new("scenes.axes", "structure — ровно та структура, что выбрана в решениях режиссуры; акцентный приём из решений есть в devices"),
        .. SceneChecks.Rules,
    ];

    public static Vocabulary Devices(Vocabularies vocabularies) =>
        new(vocabularies.Devices.Name, [.. vocabularies.Devices.Entries.Where(e => !CodeOnly.Contains(e.Id))]);

    public static IReadOnlySet<string> ShortSteps(Concept concept, VideoScript script)
    {
        if (concept.Lines is not { Count: > 0 } lines)
            return script.Steps.Select(s => s.Id).ToHashSet();
        var shortLines = lines.Where(l => l.Short).Select(l => Verbatim.Normalize(l.Text)).ToHashSet();
        return script.Steps.Where(s => shortLines.Contains(Verbatim.Normalize(s.ScreenText ?? ""))).Select(s => s.Id).ToHashSet();
    }

    public async Task<StageResult<SceneProject>> RunAsync(SiteFacts facts, Brief brief, VideoScript script, IReadOnlySet<string> shortSteps, RenderTarget target, string sourceRunId, string model, string? wishes = null, HeroObject? hero = null, string? adFormat = null, string? judgeModel = null, PromptTemplate? prompt = null, string? reasoningEffort = "low", IReadOnlyDictionary<string, string>? axes = null, int? seed = null)
    {
        prompt ??= prompts.Latest("direction", "scenes");
        var vocabularies = Vocabularies.Default;
        var devices = Devices(vocabularies);
        var between = vocabularies.Transitions.Entries.Where(e => e.Script is not null).Select(e => e.Id).ToList();
        var logo = facts.Assets.FirstOrDefault(a => a.Id == facts.LogoAssetId);
        var blurs = logo is { Kind: "image", Width: > 0 };
        var only15 = script.Steps.All(s => shortSteps.Contains(s.Id));
        var longest = only15 ? SceneChecks.ShortSeconds : SceneChecks.LongSeconds;
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["brand"] = facts.BrandName,
                ["brief"] = JsonSerializer.Serialize(brief with { Contacts = null }, PromptJson.Options),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
                ["steps"] = string.Join("\n", script.Steps.Select(s => $"- {s.Id}: {s.ScreenText} — {(shortSteps.Contains(s.Id) ? "входит в 15 с" : "только в 30 с")}")),
                ["palette"] = $"фон {facts.Colors.Background}, текст {facts.Colors.Text}, акцент {facts.Colors.Accent}",
                ["timing"] = DirectionStage.Timing(script, longest),
                ["versions"] = only15
                    ? $"Ролик только на {N(SceneChecks.ShortSeconds)} с: на сайте нет доводов для версии на {N(SceneChecks.LongSeconds)} с. Сцен only30 нет, все сцены вместе — ровно {N(SceneChecks.ShortSeconds)} с."
                    : $"Один план даёт две версии: {N(SceneChecks.ShortSeconds)} с — сцены без only30, {N(SceneChecks.LongSeconds)} с — все сцены. Шаги «только в 30 с» стоят в сценах body с only30.",
                ["fonts"] = string.Join(", ", DirectionStage.Fonts),
                ["devices"] = devices.Catalog(),
                ["maxDevices"] = DirectionStage.MaxDevices.ToString(),
                ["enter"] = vocabularies.Enter.Catalog(vocabularies.Enter.Ids.Where(id => id != CountUp)),
                ["effects"] = vocabularies.Effects.Catalog(),
                ["transitions"] = vocabularies.Transitions.Catalog(between),
                ["wishes"] = string.IsNullOrWhiteSpace(wishes) ? "нет" : wishes,
                ["assets"] = JsonSerializer.Serialize(facts.Assets.Where(x => x.Role != "logo" && x.Kind == "image").Select(x => new { x.Id, x.Description, x.Alt, x.Width, x.Height, x.Risk }), PromptJson.Options),
                ["logo"] = logo is null ? "нет" : blurs ? $"{logo.Id}, {logo.Width}×{logo.Height} px{(logo.Description is { } d ? $": {d}" : "")}; рамка не шире {DirectionStage.MaxLogoScale * (logo.Width ?? 0)} px, иначе логотип будет мыльным; рамка в пропорциях логотипа, код всё равно поставит их сам"
                    : $"{logo.Id}, векторный{(logo is { Width: > 0, Height: > 0 } ? $", пропорции {logo.Width}×{logo.Height}" : "")}{(logo.Description is { } v ? $": {v}" : "")}; рамка в пропорциях логотипа, код всё равно поставит их сам",
                ["contacts"] = DirectionStage.Contacts(brief) is { Count: > 0 } contacts ? string.Join("\n", contacts.Select(c => $"- {c}")) : "нет",
                ["figures"] = facts.Figures is { Count: > 0 } figures ? string.Join("\n", figures.Select(f => $"- {f.Shown} — {f.Caption}{(f.InferredUnit ? " (единица выведена из контекста страницы)" : "")}; {Heard(f, script)}")) : "нет",
                ["finale"] = Finale(brief, script, facts),
                ["numbers"] = string.Join("\n", DirectionStage.Numbers(brief, script).Select(n => $"- {n}")),
                ["hero"] = hero is null ? "не задан: выбери сам один предмет, который несёт сюжет" : $"{hero.Object}: {string.Join(" → ", hero.States)}",
                ["adFormat"] = adFormat is null ? "не задан" : DeviceCatalog.Sections(prompts.Latest("shared", "formats").Body, [adFormat]),
                ["zones"] = string.Join("\n", DirectionStage.Formats(target).Select(f => $"- {DirectionStage.Zone(f)}")),
                ["rules"] = HardRules.Text(Rules(target)),
                ["schema"] = JsonSerializer.Serialize(Schemas.Load(prompt.SchemaOr("direction-scenes-v1"))),
                ["textGuide"] = TextGuide.Text,
                ["maxTexts"] = HardRules.MaxTextsOnScreen.ToString(),
                ["maxWords"] = HardRules.MaxWordsOnScreen.ToString(),
                ["heroSide"] =$"{SceneCompiler.HeroSide * 100:0}% короткой стороны кадра в квадрате и {SceneCompiler.TallHeroSide * 100:0}% ширины в высоком кадре",
                ["axes"] = axes is null ? "не заданы: реши сам" : Directing.Describe(vocabularies, axes),
            },
            model,
            new { sourceRun = sourceRunId, script, shortSteps, brief, facts, wishes, hero, adFormat, target = new { target.Platform, target.Format }, axes, seed },
            prompts.Latest("shared", "fix"),
            Temperature: 0.9,
            JsonMode: true,
            MaxOutputTokens: DirectionStage.MaxOutputTokens,
            ReasoningEffort: reasoningEffort);

        return await runner.RunAsync(
            call,
            (run, reply) => CheckAsync(run.Directory, reply),
            (run, result) => result.Save(Path.Combine(run.Directory, Project)));

        async Task<StageCheck<SceneProject>> CheckAsync(string directory, string reply)
        {
            var parsed = JsonReply.Parse<SceneDirection>(reply);
            if (parsed.Error is not null)
                return new(null, [parsed.Error]);
            var steps = script.Steps.Select(s => s.Id).ToList();
            var errors = new List<string>();
            var notes = new List<string>();
            parsed = parsed with { Value = SplitFigures(Mend(parsed.Value!, vocabularies, notes), facts.Figures ?? [], notes) };
            var sites = facts.Assets.Where(a => a.Kind is "image" or "svg").Select(a => a.Id).ToHashSet();
            errors.AddRange(Missing(parsed.Value!, sites));
            if (errors.Count > 0)
                return new(new SceneProject(parsed.Value!, []), errors, Notes: notes);
            var soft = new List<string>();
            var timed = Tempo.Apply(parsed.Value! with { Tempo = axes?.GetValueOrDefault("tempo") ?? parsed.Value!.Tempo, Camera = axes?.GetValueOrDefault("camera") ?? parsed.Value!.Camera, Only15 = only15 ? true : null }, vocabularies);
            var plan = timed.Plan;
            soft.AddRange(timed.Errors);
            var scenes = plan.Scenes ?? [];

            DirectionStage.Style(plan.Metaphor, plan.Motif, plan.Motion, plan.Signature, plan.Palette, plan.Fonts, soft);
            DirectionStage.Devices(plan.Devices, steps, devices, soft);
            for (var i = 0; i < scenes.Count; i++)
                for (var k = 0; k < (scenes[i].Elements ?? []).Count; k++)
                    if (string.IsNullOrWhiteSpace(scenes[i].Elements[k].What))
                        soft.Add(Fail("plan.fields", $"/scenes/{i}/elements/{k}/what: must not be empty"));
            soft.AddRange(SceneChecks.Check(plan, steps, shortSteps, vocabularies));
            if (axes?.GetValueOrDefault("structure") is { } structure && plan.Structure != structure)
                soft.Add(Fail("scenes.axes", $"/structure: \"{plan.Structure}\" — the directing decision is \"{structure}\"; build the video that way"));
            if (axes?.GetValueOrDefault(Directing.Accent) is { } accent && !(plan.Devices ?? []).Any(d => d.Id == accent))
                soft.Add(Fail("scenes.axes", $"/devices: the directing decision gives the accent device \"{accent}\"; add it to devices and show it in a key scene"));
            DirectionStage.Clickbait(Drawn(plan), script, soft, notes);
            DirectionStage.Clickbait(Prose(plan), script, [], notes);

            for (var i = 0; i < scenes.Count; i++)
            {
                var flat = scenes[i].Elements.Select(Flat).ToList();
                var prefix = $"/scenes/{i}/elements";
                var content = DirectionStage.FigureErrors(flat, facts.Figures ?? [], script.Steps.Select(s => s.ScreenText ?? "")).ToList();
                content.AddRange(i == scenes.Count - 1 ? DirectionStage.FinaleErrors(flat, facts, brief, scenes[i].Duration) : DirectionStage.OtherContactErrors(flat, brief));
                soft.AddRange(content.Select(e => e.Replace("/elements", prefix)));
            }

            if (facts.Figures is { Count: > 0 } siteFigures)
            {
                var shown = siteFigures.Select(f => Verbatim.Normalize(f.Shown)).ToHashSet();
                plan = plan with
                {
                    Fonts = plan.Fonts with { Figure = plan.Fonts.Figure ?? DirectionStage.DefaultFigureFont },
                    Scenes = [.. scenes.Select(s => s with { Elements = [.. s.Elements.Select(e => e.Text is { } t && shown.Contains(Verbatim.Normalize(t)) ? e with { Font = "figure" } : e)] })],
                };
            }
            plan = plan with { Scenes = [.. plan.Scenes.Select(s => s with { Elements = [.. s.Elements.Select(e => Uncounted(e, notes))] })] };

            if (logo is { Width: > 0, Height: > 0 })
                plan = plan with { Scenes = [.. plan.Scenes.Select(s => s with { Elements = [.. s.Elements.Select(e => e.Asset == logo.Id ? e with { MaxWidth = blurs ? DirectionStage.MaxLogoScale * logo.Width : null, Ratio = (double)logo.Width!.Value / logo.Height!.Value } : e)] })] };
            var project = Path.Combine(directory, Project);
            var assets = CopyAssets(plan, project);
            foreach (var format in DirectionStage.Formats(target).Select(f => f with { Duration = (int)longest }))
            {
                CompiledScenes compiled;
                try
                {
                    compiled = await SceneCompiler.CompileAsync(plan, format, project, assets, vocabularies);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    errors.Add($"[{format.Format}] the plan cannot be built: {e.Message}");
                    continue;
                }
                soft.AddRange(compiled.Errors.Concat(LogoErrors(plan, compiled.Elements)).Select(e => $"[{format.Format}] {e}"));
                errors.AddRange(compiled.Collisions.Select(e => Fail("scenes.over", $"[{format.Format}] {e}")));
                notes.AddRange(compiled.Notes.Select(n => $"[{format.Format}] {n}"));
                notes.AddRange(TextGuide.Fonts(compiled.Elements, format).Select(n => $"[{format.Format}] {n}"));
            }
            if (errors.Count > 0)
                return new(new SceneProject(plan, []), errors, Notes: notes);

            notes.AddRange(soft);
            notes.AddRange(TextGuide.Timing(plan));
            if (axes?.GetValueOrDefault("background") != "palette-color")
                notes.AddRange(TextGuide.Backgrounds(plan));
            var texts = plan.Scenes.SelectMany((s, i) => s.Elements.Select((e, k) => (e.Id, $"/scenes/{i}/elements/{k}/text", e.Text))).ToList();
            notes.AddRange(await DirectionStage.ClaimNotes(runner, prompts, texts, script, brief, facts, judgeModel ?? model));
            return new(new SceneProject(plan, assets), [], Notes: notes);
        }

        Dictionary<string, string> CopyAssets(SceneDirection plan, string project)
        {
            var assets = new Dictionary<string, string>();
            foreach (var id in plan.Scenes.SelectMany(s => s.Elements).Select(e => e.Asset).OfType<string>().Distinct())
            {
                var asset = facts.Assets.First(a => a.Id == id);
                var path = asset.File.StartsWith("assets/") ? asset.File : $"assets/{asset.File}";
                var file = Path.Combine(project, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Copy(Path.Combine(facts.SnapshotDirectory, asset.File), file, true);
                assets[id] = path;
            }
            return assets;
        }

        IEnumerable<string> LogoErrors(SceneDirection plan, List<PlanElement> placed)
        {
            if (!blurs)
                yield break;
            var ids = plan.Scenes.SelectMany(s => s.Elements).Where(e => e.Asset == logo.Id).Select(e => e.Id).ToHashSet();
            foreach (var e in placed.Where(p => ids.Contains(p.Id) && p.Box is { } box && box.W > DirectionStage.MaxLogoScale * logo.Width + 1))
                yield return Fail("plan.logo", $"#{e.Id}: logo {logo.Id} is {logo.Width} px wide, a {Math.Round(e.Box!.W)} px slot blurs it; keep its width at most {DirectionStage.MaxLogoScale * logo.Width} px in this format");
        }
    }

    static string Heard(SiteFigure figure, VideoScript script) =>
        script.Steps.FirstOrDefault(s => Verbatim.Normalize(s.ScreenText ?? "").Contains(Verbatim.Normalize(figure.Shown))) is { } step
            ? $"звучит в шаге {step.Id}"
            : "в сценарии не звучит";

    static string Finale(Brief brief, VideoScript script, SiteFacts facts)
    {
        if (brief.MainOffer is not { } offer)
            return "Финал: у ролика нет оффера, главная надпись финала — бренд; в финале нет сумм и процентов.";
        var line = script.Steps.FirstOrDefault(s => s.Goal == "offer")?.ScreenText ?? offer.Text;
        var split = (facts.Figures ?? []).FirstOrDefault(f => Verbatim.Numbers(f.Text) is { Count: > 0 } own && own.All(Verbatim.Numbers(line).Contains) && Verbatim.Normalize(line) != Verbatim.Normalize(f.Shown)) is { } inLine
            ? $" В строке оффера фигура «{inLine.Shown}»: поставь её отдельным элементом ровно «{inLine.Shown}», остальные слова — рядом."
            : "";
        return FinaleText(offer, line, facts, split.Length > 0) + split;
    }

    static string FinaleText(BriefOffer offer, string line, SiteFacts facts, bool figureInLine)
    {
        if (offer.Price is not { } price || !Brief.Shows(line, price))
            return $"Финал: оффер «{line}». У оффера нет цены: в финале нет {(figureInLine ? "других " : "")}сумм и процентов, главная надпись финала — оффер.";
        var digits = price.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        var shown = (facts.Figures ?? []).FirstOrDefault(f => new string([.. f.Shown.Where(char.IsDigit)]) == digits)?.Shown ?? $"{digits} ₽";
        return $"Финал: оффер «{line}», цена «{shown}»{(offer.Terms is { Length: > 0 } terms ? $", условия «{terms}»" : "")}.";
    }

    static SceneElement Uncounted(SceneElement e, List<string> notes)
    {
        if (e.Enter is not { Preset: CountUp } enter)
            return e;
        notes.Add($"#{e.Id}: fades in instead of {CountUp}, which would show numbers that are not on the site");
        return e with { Enter = enter with { Preset = "fade", Params = null } };
    }

    static PlanElement Flat(SceneElement e) => new(
        e.Id, $"{e.What} {e.Asset}".Trim(), e.Purpose, null,
        new PlanMove(e.Enter?.At ?? 0, e.Enter?.Preset ?? "stands", 0),
        e.Exit is { } exit ? new PlanMove(exit.At, exit.Preset, 0) : null,
        Text: e.Text, Role: e.Role);

    static IEnumerable<string> Missing(SceneDirection plan, IReadOnlySet<string> sites)
    {
        if (plan.Scenes is not { Count: > 0 })
            yield return "/scenes: the plan has no scenes";
        var graphics = plan.Graphics ?? [];
        for (var i = 0; i < (plan.Scenes ?? []).Count; i++)
            for (var k = 0; k < (plan.Scenes![i].Elements ?? []).Count; k++)
            {
                var e = plan.Scenes[i].Elements[k];
                if (e.Asset is { } asset && !sites.Contains(asset))
                    yield return $"/scenes/{i}/elements/{k}/asset: \"{asset}\" is not a site photo or logo, use one of: {string.Join(", ", sites)}";
                if (e.Graphic is { } name && !graphics.ContainsKey(name))
                    yield return $"/scenes/{i}/elements/{k}/graphic: \"{name}\" is not in graphics, use one of: {string.Join(", ", graphics.Keys)}";
            }
    }

    public static SceneDirection Mend(SceneDirection plan, Vocabularies vocabularies, List<string> notes)
    {
        var between = vocabularies.Transitions.Entries.Where(e => e.Script is not null).Select(e => e.Id).ToHashSet();
        var seen = new HashSet<string>();
        PresetUse? Fixed(PresetUse? use, Vocabulary vocabulary, string where, string fallback)
        {
            if (use is null)
                return null;
            if (vocabulary.Find(use.Preset) is null)
            {
                notes.Add($"{where}: preset \"{use.Preset}\" is not in {vocabulary.Name}; the code uses {fallback}");
                return use with { Preset = fallback, Params = null };
            }
            if (vocabulary.Validate(use.Preset, use.Params, where).Count > 0)
            {
                notes.Add($"{where}: params of {use.Preset} are out of the dictionary; the code uses its defaults");
                return use with { Params = null };
            }
            return use;
        }
        SceneElement Element(SceneElement e)
        {
            if (!seen.Add(e.Id))
            {
                var id = Enumerable.Range(2, 100).Select(n => $"{e.Id}-{n}").First(seen.Add);
                notes.Add($"#{e.Id} repeats an id; the code renames it #{id}");
                e = e with { Id = id };
            }
            if (new[] { e.Text, e.Asset, e.Graphic }.Count(v => !string.IsNullOrWhiteSpace(v)) > 1)
            {
                notes.Add($"#{e.Id} sets more than one of text, asset and graphic; the code keeps {(e.Text is not null ? "the text" : "the asset")}");
                e = e.Text is not null ? e with { Asset = null, Graphic = null } : e with { Graphic = null };
            }
            if (e.Graphic is { } name && plan.Graphics?.GetValueOrDefault(name) is { States.Count: > 0 } graphic)
            {
                if (e.State is { } state && !graphic.States.ContainsKey(state))
                {
                    notes.Add($"#{e.Id}: \"{state}\" is not a state of {name}; the code starts from {graphic.States.Keys.First()}");
                    e = e with { State = graphic.States.Keys.First() };
                }
                if (e.States?.Any(c => !graphic.States.ContainsKey(c.State)) == true)
                {
                    notes.Add($"#{e.Id}: changes to states that {name} does not have are dropped");
                    e = e with { States = [.. e.States.Where(c => graphic.States.ContainsKey(c.State))] };
                }
            }
            var id2 = e.Id;
            var effects = e.Effects?.Where(f =>
            {
                if (vocabularies.Effects.Find(f.Preset) is not null)
                    return true;
                notes.Add($"#{id2}/effects: effect \"{f.Preset}\" is not in the dictionary; the code drops it");
                return false;
            }).Select(f => Fixed(f, vocabularies.Effects, $"#{id2}/effects", f.Preset)!).ToList();
            return e with { Enter = Fixed(e.Enter, vocabularies.Enter, $"#{e.Id}/enter", "fade"), Exit = Fixed(e.Exit, vocabularies.Enter, $"#{e.Id}/exit", "fade"), Effects = effects };
        }
        PresetUse? Transition(PresetUse? t, int i)
        {
            if (i == 0 || t is null)
                return null;
            if (!between.Contains(t.Preset))
            {
                notes.Add($"/scenes/{i}/transitionIn: \"{t.Preset}\" does not work between scenes; the code uses crossfade");
                return t with { Preset = "crossfade", Params = null };
            }
            return Fixed(t, vocabularies.Transitions, $"/scenes/{i}/transitionIn", "crossfade");
        }
        SceneElement On(SceneElement e, DirectedScene scene)
        {
            if (e.On is not { } on || scene.Elements.Any(o => o.Id == on && o.Id != e.Id && (o.Asset is not null || o.Graphic is not null)))
                return e;
            notes.Add($"#{e.Id}: on \"{on}\" is not a photo or a graphic of its scene; the code drops it");
            return e with { On = null };
        }
        return plan with
        {
            Scenes = [.. (plan.Scenes ?? []).Select((scene, i) => scene with
            {
                Elements = [.. (scene.Elements ?? []).Select(Element).Select(e => On(e, scene))],
                TransitionIn = Transition(scene.TransitionIn, i),
            })],
        };
    }

    public static SceneDirection SplitFigures(SceneDirection plan, IReadOnlyList<SiteFigure> figures, List<string> notes)
    {
        if (figures.Count == 0)
            return plan;
        return plan with
        {
            Scenes = [.. (plan.Scenes ?? []).Select(scene => scene with
            {
                Elements = [.. (scene.Elements ?? []).SelectMany(e =>
                {
                    if (e.Text is not { } text || e.Role == "contact")
                        return new[] { e };
                    foreach (var figure in figures)
                    {
                        if (Verbatim.Normalize(text) == Verbatim.Normalize(figure.Shown))
                            break;
                        var match = Regex.Match(text, string.Join(@"\s*", figure.Shown.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape)), RegexOptions.IgnoreCase);
                        if (!match.Success)
                            continue;
                        var rest = Regex.Replace(text.Remove(match.Index, match.Length), @"\s{2,}", " ").Trim(' ', ',', '—', '–', '-', ':', '·');
                        notes.Add($"#{e.Id}: «{text}» holds the figure «{figure.Shown}»; the code shows the figure as its own element #{e.Id}-figure");
                        var own = e with { Id = $"{e.Id}-figure", What = $"{figure.Shown} — {figure.Caption}", Text = figure.Shown, Font = "figure", AttachTo = null };
                        return rest.Any(char.IsLetterOrDigit) ? new[] { e with { Text = rest }, own } : new[] { own with { Id = e.Id } };
                    }
                    return new[] { e };
                })],
            })],
        };
    }

    static IEnumerable<(string Path, string? Text)> Prose(SceneDirection plan)
    {
        yield return ("/metaphor", plan.Metaphor);
        yield return ("/motif", plan.Motif);
        yield return ("/motion", plan.Motion);
        yield return ("/signature", plan.Signature);
        for (var i = 0; i < (plan.Scenes ?? []).Count; i++)
            for (var j = 0; j < (plan.Scenes![i].Steps ?? []).Count; j++)
                yield return ($"/scenes/{i}/steps/{j}/frame", plan.Scenes[i].Steps![j].Frame);
    }

    static IEnumerable<(string Path, string? Text)> Drawn(SceneDirection plan)
    {
        foreach (var (name, graphic) in plan.Graphics ?? [])
        {
            yield return ($"/graphics/{name}/what", graphic.What);
            foreach (var (state, look) in graphic.States ?? [])
                yield return ($"/graphics/{name}/states/{state}", look);
        }
        for (var i = 0; i < (plan.Scenes ?? []).Count; i++)
            for (var k = 0; k < (plan.Scenes![i].Elements ?? []).Count; k++)
                yield return ($"/scenes/{i}/elements/{k}", $"{plan.Scenes[i].Elements![k].What} {plan.Scenes[i].Elements[k].Text}");
    }

    public static string ShotList(SceneDirection plan, VideoScript script)
    {
        plan = Tempo.Apply(plan, Vocabularies.Default).Plan;
        var text = new StringBuilder($"{plan.Structure ?? "scenes"}: {plan.Signature}\n");
        text.AppendLine($"Версия 15 с: {string.Join(" → ", SceneChecks.Scenes(plan, (int)SceneChecks.ShortSeconds).Select(s => s.Id))}");
        text.AppendLine(plan.Only15 == true ? "Версии 30 с нет: на сайте нет доводов сверх 15 с. Сцены:" : "Версия 30 с:");
        var start = 0.0;
        foreach (var scene in plan.Scenes)
        {
            text.AppendLine($"  {N(start)}–{N(start + scene.Duration)} с · сцена {scene.Id} ({scene.Role}{(scene.Only30 == true ? ", только 30 с" : "")}){(scene.TransitionIn is { } t ? $" · вход {t.Preset}" : "")}");
            foreach (var step in scene.Steps)
                text.AppendLine($"    {N(start + step.Start)}–{N(start + step.End)} · {step.StepId} · {script.Steps.FirstOrDefault(s => s.Id == step.StepId)?.ScreenText}");
            foreach (var e in scene.Elements)
                text.AppendLine($"      #{e.Id} {e.What}{(e.Text is { } said ? $" «{said}»" : "")}{(e.Graphic is { } g ? $" [{g}: {e.State}{string.Concat((e.States ?? []).Select(c => $" → {c.State} в {N(start + c.At)}"))}]" : "")} · {e.Enter?.Preset ?? "стоит"} {N(start + (e.Enter?.At ?? 0))}{(e.Exit is { } x ? $" · {x.Preset} {N(start + x.At)}" : "")}");
            start += scene.Duration;
        }
        return text.ToString().TrimEnd();
    }

    static string N(double value) => Math.Round(value, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

    static string Fail(string code, string message) => message;
}
