using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Creoteca.Render.Security;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public sealed record FreeformNote(string ScriptStepId, string Goal, string VisualIdea, string Reason);

public sealed record ScenePlan(string DocumentJson, string ProjectDirectory, List<FreeformNote> FreeformNotes);

public sealed record IllustrationResult(string File, IReadOnlyList<string> Removed);

public static class BlockGuide
{
    static readonly Dictionary<string, string> Purposes = new()
    {
        ["big-text"] = "Крупный заголовок и подзаголовок на фоне бренда.",
        ["number-highlight"] = "Одно крупное значение: число, цена, срок, процент — и подпись к нему.",
        ["quote"] = "Цитата крупным шрифтом и её автор.",
        ["icon-list"] = "Заголовок и список коротких пунктов с иконками; пункты появляются по очереди.",
        ["split-compare"] = "Две колонки рядом (в 9:16 одна над другой) для сравнения двух состояний или вариантов.",
        ["image-caption"] = "Фото на весь кадр и подпись в плашке.",
        ["illustration"] = "Векторная иллюстрация с лёгким покачиванием и подпись.",
        ["gallery"] = "Смена 2–6 фото с медленным наездом камеры и подписью.",
        ["video-clip"] = "Фрагмент видео с сайта на весь кадр без звука и подпись.",
        ["logo-cta"] = "Логотип, короткий заголовок и кнопка призыва к действию.",
        ["freeform"] = "Свободная композиция из слоёв. Только когда ни один блок выше не подходит к шагу сценария.",
    };

    static readonly Dictionary<string, string> FontPairs = new()
    {
        ["modern"] = "Manrope + Inter: современный нейтральный",
        ["bold"] = "Unbounded + Golos Text: яркий, крупные цифры и цены",
        ["premium"] = "Cormorant Garamond + Inter: премиальный",
        ["elegant"] = "Playfair Display + Manrope: элегантный",
        ["promo"] = "Oswald + Montserrat: акции, ударные заголовки",
        ["soft"] = "Comfortaa + Onest: мягкий, дружелюбный, детский",
    };

    public static string Describe()
    {
        var text = new StringBuilder();
        text.AppendLine("## Блоки");
        foreach (var (name, block) in BlockCatalog.Blocks)
        {
            text.AppendLine($"### {name}");
            text.AppendLine(Purposes.GetValueOrDefault(name, ""));
            foreach (var slot in block.Slots)
                text.AppendLine($"- `{slot.Name}` — {SlotText(slot)}, {(slot.Required ? "обязательный" : "необязательный")}");
            if (block.HasLayers)
                text.AppendLine("- слотов нет, вместо них поле `layers` (см. ниже)");
            text.AppendLine();
        }

        text.AppendLine("## Параметры сцены `params` (все необязательные)");
        text.AppendLine("- `direction`: up | down | left | right — направление появления текста");
        text.AppendLine("- `accent`: #RRGGBB — акцентный цвет вместо цвета бренда");
        text.AppendLine("- `speed`: 0.25..4 — скорость видео в `video-clip`");
        text.AppendLine();
        text.AppendLine("## Переходы `transitionIn`");
        text.AppendLine("- `{ \"type\": \"cut\" }` — склейка. Первая сцена всегда cut.");
        text.AppendLine("- `{ \"type\": \"crossfade\", \"duration\": 0.5 }` — наплыв.");
        text.AppendLine("- `{ \"type\": \"flyTo\", \"fromElementId\": \"…\", \"toElementId\": \"…\" }` — элемент прошлой сцены перелетает в позицию элемента этой сцены.");
        text.AppendLine();
        text.AppendLine("## Слои `freeform`");
        text.AppendLine("Слой: `id`, `kind` (text | image | shape), `x`, `y`, `width`, `height` — доли безопасной области 0..1, x + width ≤ 1, y + height ≤ 1.");
        text.AppendLine($"text: `text` до {BlockCatalog.LayerTextMaxLength} символов, `font` (heading | body), `size` 2..30 (в процентах от короткой стороны кадра), `weight` (400 | 600 | 700), `align` (left | center | right), `color`.");
        text.AppendLine("image: `asset`. shape: `shape` (rect | circle), `color`. Цвет — #RRGGBB или background | text | accent.");
        text.AppendLine("`animations`: список `{ \"preset\", \"start\", \"duration\" }` и параметры пресета:");
        text.AppendLine("- fadeIn, fadeOut; slideIn (`direction`); scaleIn; sway (`angle` 0..30); colorSweep (`color`); kenBurns (`direction`); parallax (`depth` 0..1, `direction`).");
        text.AppendLine("- `easing`: linear | ease-in | ease-out | ease-in-out. Время в секундах от начала сцены.");
        text.AppendLine();
        text.AppendLine("## Пары шрифтов `fonts`");
        foreach (var (id, description) in FontPairs)
            text.AppendLine($"- `{id}` — {description}");
        text.AppendLine();
        text.AppendLine("## Иконки для `icon-list`");
        text.AppendLine(string.Join(", ", IconLibrary.Default.Names.Order()));
        return text.ToString();
    }

    static string SlotText(SlotDefinition slot) => slot.Kind switch
    {
        SlotKind.Text => $"текст до {slot.MaxLength} символов",
        SlotKind.Asset => $"ассет ({string.Join(", ", slot.AssetKinds ?? ["image", "svg"])})",
        SlotKind.List => $"список {slot.MinItems}–{slot.MaxItems} пунктов, у пункта `id`, `text` до {slot.MaxLength} символов и необязательная `icon`",
        _ => $"список {slot.MinItems}–{slot.MaxItems} элементов с `id` и `asset` ({string.Join(", ", slot.AssetKinds ?? ["image"])})",
    };
}

public sealed class ScenePlanStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "ScenePlan";

    public async Task<StageResult<ScenePlan>> RunAsync(SiteFacts facts, Brief brief, VideoScript script, Targets targets, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        var catalog = AssetCatalog(facts, script);
        var call = new StageCall(
            StageName,
            prompt ?? prompts.Latest("scene-plan", "default"),
            new Dictionary<string, string>
            {
                ["blocks"] = BlockGuide.Describe(),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["assets"] = JsonSerializer.Serialize(catalog.Select(a => new { a.Id, a.Kind, a.Role, a.Alt, a.Description, a.Risk, a.Width, a.Height, a.Duration }), PromptJson.Options),
                ["formats"] = string.Join(", ", targets.Formats),
                ["durations"] = string.Join(", ", targets.Durations),
            },
            model,
            new { sourceRun = sourceRunId, targets, script, brief, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.4,
            JsonMode: true);

        return await runner.RunAsync(
            call,
            (run, reply) => CheckAsync(run, reply, facts, brief, catalog, script, targets),
            (run, plan) =>
            {
                File.WriteAllText(Path.Combine(plan.ProjectDirectory, "document.json"), plan.DocumentJson);
                run.WriteFile("freeform.json", JsonSerializer.Serialize(plan.FreeformNotes, PromptJson.Options));
            });
    }

    static List<SiteAsset> AssetCatalog(SiteFacts facts, VideoScript script) =>
        facts.Assets
            .Concat(script.Steps.Where(s => s.Illustration is not null)
                .Select(s => new SiteAsset($"illustration-{s.Id}", "svg", "illustration", $"illustrations/{s.Id}.svg", s.Illustration, null, null, null)))
            .ToList();

    static async Task<StageCheck<ScenePlan>> CheckAsync(RunStore.RunWriter run, string reply, SiteFacts facts, Brief brief, List<SiteAsset> catalog, VideoScript script, Targets targets)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(JsonReply.Unfence(reply)) as JsonObject ?? throw new JsonException("Response must be a JSON object");
        }
        catch (JsonException e)
        {
            return new(null, [$"Response is not valid JSON: {e.Message}"]);
        }
        if (root["scenes"] is not JsonArray scenes || root["fonts"]?.GetValueKind() != JsonValueKind.String)
            return new(null, ["Response must have \"fonts\" (string) and \"scenes\" (array)"]);

        List<FreeformNote> notes;
        try
        {
            notes = root["freeformNotes"]?.Deserialize<List<FreeformNote>>(JsonReply.Options) ?? [];
        }
        catch (JsonException)
        {
            return new(null, ["\"freeformNotes\" must be an array of { scriptStepId, goal, visualIdea, reason }"]);
        }
        var project = Path.Combine(run.Directory, "project");
        var used = UsedAssets(scenes);
        if (facts.LogoAssetId is { } logo)
            used.Add(logo);
        var assets = new JsonArray();
        foreach (var asset in catalog.Where(a => used.Contains(a.Id)))
            assets.Add(CopyAsset(asset, facts, project));

        var document = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["brand"] = new JsonObject
            {
                ["palette"] = new JsonObject { ["background"] = facts.Colors.Background, ["text"] = facts.Colors.Text, ["accent"] = facts.Colors.Accent },
                ["fonts"] = root["fonts"]!.GetValue<string>(),
                ["logo"] = facts.LogoAssetId is { } id && catalog.Any(a => a.Id == id) ? id : null,
            },
            ["assets"] = assets,
            ["scenes"] = scenes.DeepClone(),
            ["targets"] = JsonSerializer.SerializeToNode(targets, JsonReply.Options),
        };
        if (document["brand"]!["logo"] is null)
            document["brand"]!.AsObject().Remove("logo");
        var json = document.ToJsonString(PromptJson.Options);
        var plan = new ScenePlan(json, project, notes);

        var errors = SceneValidator.Validate(json).Select(Format).ToList();
        var steps = script.Steps.Select(s => s.Id).ToHashSet();
        for (var i = 0; i < scenes.Count; i++)
        {
            var scene = scenes[i] as JsonObject;
            var stepId = scene?["scriptStepId"]?.GetValueKind() == JsonValueKind.String ? scene["scriptStepId"]!.GetValue<string>() : null;
            if (stepId is null || !steps.Contains(stepId))
                errors.Add($"/scenes/{i}/scriptStepId: unknown script step '{stepId}', use step ids from the script");
            if (scene?["block"]?.ToString() == "freeform" && !notes.Any(n => n.ScriptStepId == stepId))
                errors.Add($"/freeformNotes: add a note for the freeform scene {i} with its scriptStepId, goal, visualIdea and reason");
            CheckQuality(scenes[i], i, catalog, errors);
            if (scene?["block"]?.ToString() == "logo-cta" && scene["slots"]?["headline"]?["text"] is JsonValue headline
                && headline.GetValueKind() == JsonValueKind.String
                && new[] { facts.BrandName, brief.Product?.Name }.Any(name => !string.IsNullOrWhiteSpace(name) && Verbatim.Normalize(name) == Verbatim.Normalize(headline.GetValue<string>())))
                errors.Add($"/scenes/{i}/slots/headline: the logo already shows the brand name; write the reason to act now, for example the offer or the main benefit");
        }
        if (script.FirstFrame is { } firstFrame && scenes.Count > 0 && script.Steps.Count > 0 && scenes[0] is JsonObject opening)
        {
            if (opening["scriptStepId"]?.ToString() != script.Steps[0].Id)
                errors.Add($"/scenes/0/scriptStepId: the video must open with the hook step '{script.Steps[0].Id}'");
            if (opening["block"]?.ToString() == "logo-cta")
                errors.Add("/scenes/0/block: do not open with the logo; open with the pain the avatar recognizes");
            var openingText = Verbatim.Normalize(string.Join(' ', Texts(opening["slots"]).Concat(Texts(opening["layers"]))));
            if (!openingText.Contains(Verbatim.Normalize(firstFrame.Text)))
                errors.Add($"/scenes/0: the first scene must show the first frame text \"{firstFrame.Text}\" as its main text");
            var hookStep = script.Steps[0];
            string[] painVisuals = hookStep.Illustration is not null ? [$"illustration-{hookStep.Id}"] : [.. hookStep.Assets];
            if (painVisuals.Length > 0 && !UsedAssets(opening).Overlaps(painVisuals))
                errors.Add($"/scenes/0: the first scene must show the pain visual {string.Join(" or ", painVisuals)} next to the first frame text, for example in the illustration or image-caption block");
        }
        if (errors.Count > 0)
            return new(plan, errors);

        foreach (var target in RenderTargets.Resolve(targets, PlatformProfiles.Default).Targets.DistinctBy(t => (t.Platform, t.Format)))
        {
            await using var session = await PlayerSession.OpenAsync(json, project, target);
            errors.AddRange((await LayoutValidator.ValidateAsync(session, json)).Select(Format));
        }
        return new(plan, errors);
    }

    static string Format(ValidationError e) => $"{e.Path}: {e.Code} {e.Message}";

    static readonly Dictionary<string, string[]> FullFrameSlots = new()
    {
        ["image-caption"] = ["image"],
        ["gallery"] = ["images"],
        ["video-clip"] = ["video"],
    };

    static void CheckQuality(JsonNode? scene, int index, List<SiteAsset> catalog, List<string> errors)
    {
        if (scene is not JsonObject s)
            return;
        var text = string.Join(' ', Texts(s["slots"]).Concat(Texts(s["layers"])));
        if (s["duration"] is JsonObject { } d && d["base"] is JsonValue baseValue && baseValue.TryGetValue<double>(out var duration)
            && QualityRules.TooShort(duration, text, QualityRules.MinSceneSeconds))
            errors.Add($"/scenes/{index}/duration/base: {QualityRules.Words(text)} words on screen need at least {QualityRules.Seconds(QualityRules.NeededSeconds(text, QualityRules.MinSceneSeconds))} s, got {QualityRules.Seconds(duration)} s; merge short scenes or shorten the text");

        if (s["block"]?.ToString() is not { } block || !FullFrameSlots.TryGetValue(block, out var slotNames) || s["slots"] is not JsonObject slots)
            return;
        foreach (var slot in slotNames)
        {
            if (slots[slot] is not JsonObject node)
                continue;
            var references = node["items"] is JsonArray items
                ? items.Select((item, k) => (Path: $"/scenes/{index}/slots/{slot}/items/{k}/asset", Id: (item as JsonObject)?["asset"]?.ToString()))
                : [(Path: $"/scenes/{index}/slots/{slot}/asset", Id: node["asset"]?.ToString())];
            foreach (var (path, id) in references)
                if (catalog.FirstOrDefault(a => a.Id == id) is { Width: { } w, Height: { } h } && !QualityRules.FitsFullFrame(w, h))
                    errors.Add($"{path}: {w}x{h} is too wide or too tall for a full-frame block, the crop would lose the subject; choose a photo with aspect between 1:2 and 2:1 or another block");
        }
    }

    static IEnumerable<string> Texts(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => p.Key == "text" && p.Value?.GetValueKind() == JsonValueKind.String ? [p.Value.GetValue<string>()] : Texts(p.Value)),
        JsonArray a => a.SelectMany(Texts),
        _ => [],
    };

    static HashSet<string> UsedAssets(JsonNode? node)
    {
        var used = new HashSet<string>();
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o:
                    foreach (var (key, value) in o)
                    {
                        if (key == "asset" && value?.GetValueKind() == JsonValueKind.String)
                            used.Add(value.GetValue<string>());
                        Walk(value);
                    }
                    break;
                case JsonArray a:
                    foreach (var item in a)
                        Walk(item);
                    break;
            }
        }
        Walk(node);
        return used;
    }

    static JsonObject CopyAsset(SiteAsset asset, SiteFacts facts, string project)
    {
        var path = asset.File.StartsWith("assets/") ? asset.File : $"assets/{asset.File}";
        var target = Path.Combine(project, path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (asset.Role == "illustration")
        {
            if (!File.Exists(target))
                File.WriteAllText(target, Placeholder(facts.Colors));
        }
        else
            File.Copy(Path.Combine(facts.SnapshotDirectory, asset.File), target, true);

        var node = new JsonObject
        {
            ["id"] = asset.Id,
            ["kind"] = asset.Kind,
            ["source"] = asset.Role == "illustration" ? "llm" : "site",
            ["path"] = path,
        };
        if (asset.Kind == "video")
            node["video"] = new JsonObject { ["duration"] = asset.Duration, ["start"] = 0, ["end"] = asset.Duration, ["hasAudio"] = false };
        return node;
    }

    static string Placeholder(SitePalette palette) =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 400"><circle cx="200" cy="200" r="150" fill="{palette.Accent}"/></svg>""";
}

public sealed class IllustrationStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Illustration";

    public async Task<StageResult<IllustrationResult>> RunAsync(ScenePlan plan, ScriptStep step, SitePalette palette, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        var file = Path.Combine(plan.ProjectDirectory, "assets", "illustrations", $"{step.Id}.svg");
        string? svg = null;
        var call = new StageCall(
            StageName,
            prompt ?? prompts.Latest("illustration", "default"),
            new Dictionary<string, string>
            {
                ["description"] = step.Illustration ?? step.VisualIdea,
                ["visualIdea"] = step.VisualIdea,
                ["screenText"] = step.ScreenText,
                ["palette"] = $"фон {palette.Background}, текст {palette.Text}, акцент {palette.Accent}",
            },
            model,
            new { sourceRun = sourceRunId, project = plan.ProjectDirectory, step, palette },
            prompts.Latest("shared", "fix"),
            Temperature: 0.6);

        return await runner.RunAsync(
            call,
            reply =>
            {
                var start = reply.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
                var end = reply.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
                if (start < 0 || end < start)
                    return new StageCheck<IllustrationResult>(null, ["Response must contain one SVG document <svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"…\">…</svg>"]);
                try
                {
                    var result = SvgSanitizer.Sanitize(reply[start..(end + "</svg>".Length)]);
                    svg = result.Svg;
                    var errors = result.Svg.Contains("viewBox=") ? [] : new List<string> { "/svg: the root element needs a viewBox attribute" };
                    return new StageCheck<IllustrationResult>(new IllustrationResult(file, result.Removed), errors);
                }
                catch (SvgRejectedException e)
                {
                    return new StageCheck<IllustrationResult>(null, [$"SVG was rejected: {e.Message}"]);
                }
            },
            (run, result) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, svg);
                run.WriteFile("illustration.svg", svg!);
            });
    }
}
