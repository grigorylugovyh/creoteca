using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Stages;

public sealed record CompositionResult(string ProjectDirectory, Composition Composition);

public sealed partial class CompositionStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Composition";
    public const int MaxOutputTokens = 64000;
    public const int MaxFixAttempts = 1;
    static readonly HashSet<string> VisualDefects = ["text.covered", "text.clipped", "text.overlap", "text.contrast", "text.wrap", "shape.attr"];
    const double FinaleSeconds = Creoteca.Render.Validation.HardRules.FinaleSeconds;
    const double VisibleOpacity = 0.95;
    const int MaxPhotos = 6;
    const double MinShownWords = 0.8;

    public Task<StageResult<CompositionResult>> RunAsync(SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, string sourceRunId, string model, PromptTemplate? prompt = null, CreativeDirection? direction = null, string? reasoningEffort = "low") =>
        RunCallAsync(Call(facts, brief, script, target, sourceRunId, model, prompt, direction, reasoningEffort), facts, brief, script, target, direction);

    public Task<StageResult<CompositionResult>> ReviseAsync(Composition previous, ArtReview review, SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, string sourceRunId, string model, CreativeDirection? direction = null, PromptTemplate? prompt = null, string? reasoningEffort = "low")
    {
        var critique = prompts.Latest("shared", "revise-composition").Render(new Dictionary<string, string>
        {
            ["fixes"] = string.Join("\n", review.Fixes.Select(f => $"- {f.Target}: {f.Problem} → {f.Fix}")),
        });
        var code = $"```html\n{previous.Html}\n```\n\n```css\n{(PlanLayout.Css(direction) is { Length: > 0 } layout ? previous.Css.Replace(layout, "").TrimEnd() : previous.Css)}\n```\n\n```js\n{previous.Js}\n```";
        var call = Call(facts, brief, script, target, sourceRunId, model, prompt, direction, reasoningEffort) with
        {
            FollowUp = [new ChatMessage(ChatRole.Assistant, code), new ChatMessage(ChatRole.User, [new TextContent(critique), .. review.Sheet is { } sheet ? [new DataContent(sheet, "image/png")] : Array.Empty<AIContent>()])],
        };
        return RunCallAsync(call, facts, brief, script, target, direction);
    }

    StageCall Call(SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, string sourceRunId, string model, PromptTemplate? prompt, CreativeDirection? direction, string? reasoningEffort)
    {
        var images = facts.Assets.Where(a => a.Kind is "image" or "svg").ToList();
        var photos = script.Steps.SelectMany(s => s.Assets ?? []).Distinct()
            .Select(id => images.FirstOrDefault(a => a.Id == id && a.Kind == "image")).OfType<SiteAsset>().Take(MaxPhotos).ToList();
        var safe = (Left: target.Width * target.SafeInsets.Left, Top: target.Height * target.SafeInsets.Top, Right: target.Width * (1 - target.SafeInsets.Right), Bottom: target.Height * (1 - target.SafeInsets.Bottom));
        return new StageCall(
            StageName,
            prompt ?? prompts.Latest("composition", "default"),
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
                ["assets"] = JsonSerializer.Serialize(images.Select(a => new { a.Id, Src = AssetPath(a), a.Role, a.Alt, a.Description, a.Risk, a.Backdrop, a.Width, a.Height }), PromptJson.Options),
                ["palette"] = $"фон {facts.Colors.Background}, текст {facts.Colors.Text}, акцент {facts.Colors.Accent}",
                ["brand"] = facts.BrandName,
                ["format"] = target.Format,
                ["width"] = Number(target.Width),
                ["height"] = Number(target.Height),
                ["duration"] = Number(target.Duration),
                ["safe"] = $"x {Number(safe.Left)}–{Number(safe.Right)}, y {Number(safe.Top)}–{Number(safe.Bottom)}",
                ["minFont"] = Number(CompositionLinter.MinFontSize(target)),
                ["rules"] = HardRules.Text(HardRules.Composition(target)),
                ["direction"] = direction is null ? "" : JsonSerializer.Serialize(direction, PromptJson.Options),
                ["layout"] = PlanLayout.Css(direction) is { Length: > 0 } layout ? layout : "нет",
                ["devices"] = direction is null ? "" : DeviceCatalog.Sections(prompts.Latest("shared", "devices").Body, direction.Devices.Select(d => d.Id)),
                ["transitions"] = direction is null ? "" : DeviceCatalog.Sections(prompts.Latest("shared", "transitions").Body, direction.Storyboard.Select(f => f.TransitionType).OfType<string>()),
                ["photos"] = photos.Count == 0 ? "нет" : string.Join("\n", photos.Select((a, i) => $"{i + 1}. {a.Id} ({AssetPath(a)}){(a.Backdrop == "white" ? ", белый фон" : "")}{(a.Description is null ? "" : $": {a.Description}")}")),
            },
            model,
            new { sourceRun = sourceRunId, target, script, brief, facts, direction },
            prompts.Latest("shared", "fix-code"),
            Temperature: 0.7,
            MaxFixAttempts: MaxFixAttempts,
            MaxOutputTokens: MaxOutputTokens,
            ReasoningEffort: reasoningEffort,
            Images: [.. photos.Select(a => new DataContent(File.ReadAllBytes(Path.Combine(facts.SnapshotDirectory, a.File)), Mime(a.File)))]);
    }

    async Task<StageResult<CompositionResult>> RunCallAsync(StageCall call, SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, CreativeDirection? direction)
    {
        var images = facts.Assets.Where(a => a.Kind is "image" or "svg").ToList();
        return await runner.RunAsync(
            call,
            (run, reply) => CheckAsync(run, reply, facts, brief, script, target, images, direction),
            (run, result) =>
            {
                var json = result.Composition.ToJson();
                File.WriteAllText(Path.Combine(result.ProjectDirectory, "composition.json"), json);
                run.WriteFile("composition.json", json);
            });
    }

    static async Task<StageCheck<CompositionResult>> CheckAsync(RunStore.RunWriter run, string reply, SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, List<SiteAsset> images, CreativeDirection? direction)
    {
        var blocks = CodeBlock().Matches(reply)
            .GroupBy(m => m.Groups[1].Value.ToLowerInvariant() == "javascript" ? "js" : m.Groups[1].Value.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.Last().Groups[2].Value.Trim());
        var missing = new[] { "html", "css", "js" }.Where(k => !blocks.ContainsKey(k)).ToList();
        if (missing.Count > 0)
            return new(null, [$"Response must contain three code blocks ```html, ```css and ```js; missing: {string.Join(", ", missing.Select(m => $"```{m}"))}"]);

        var layout = PlanLayout.Css(direction);
        var composition = new Composition(target.Format, target.Duration, blocks["html"], layout.Length == 0 ? blocks["css"] : $"{blocks["css"]}\n{layout}", blocks["js"]);
        var project = Path.Combine(run.Directory, "project");
        Directory.CreateDirectory(project);
        var code = composition.Html + composition.Css + composition.Js;
        foreach (var asset in images.Where(a => code.Contains(AssetPath(a))))
        {
            var file = Path.Combine(project, AssetPath(asset));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Copy(Path.Combine(facts.SnapshotDirectory, asset.File), file, true);
        }

        await using var session = await PlayerSession.OpenCompositionAsync(composition, project, target);
        var frames = await CompositionLinter.SampleAsync(session);
        var placement = await PlanLayout.CheckAsync(session, PlanLayout.Placed(direction));
        var warnings = placement.Where(e => !e.Contains(" layout.visible ")).ToList();
        var errors = placement.Where(e => e.Contains(" layout.visible ")).ToList();
        foreach (var e in await CompositionLinter.LintAsync(session, composition, frames))
            (VisualDefects.Contains(e.Code) ? warnings : errors).Add($"{e.Path}: {e.Code} {e.Message}");
        var notes = new List<string>();
        foreach (var e in ContentErrors(facts, brief, script, target, frames))
            (e.Contains(" must be fully on screen ") ? notes : errors).Add(e);
        return new(new CompositionResult(project, composition), errors, warnings, notes);
    }

    static IEnumerable<string> ContentErrors(SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> frames)
    {
        var visible = frames.Select(f => (f.Time, Texts: f.Texts.Where(t => t.Opacity >= VisibleOpacity).ToList())).ToList();
        var shown = visible.Select(f => Words(string.Join(' ', f.Texts.Select(t => t.Text)))).ToList();
        foreach (var step in script.Steps.Where(s => !string.IsNullOrWhiteSpace(s.ScreenText)))
        {
            var words = Words(step.ScreenText);
            var need = Math.Max(1, words.Count / QualityRules.WordsPerSecond);
            var (run, longest) = (0, 0);
            foreach (var frame in shown)
            {
                run = words.Count(frame.Contains) >= words.Count * MinShownWords ? run + 1 : 0;
                longest = Math.Max(longest, run);
            }
            if (longest * CompositionLinter.Step < need - CompositionLinter.Step)
                yield return $"{step.Id}: the script text \"{step.ScreenText}\" must be fully on screen for at least {need.ToString("0.#", CultureInfo.InvariantCulture)} s; it is shown for {(longest * CompositionLinter.Step).ToString("0.##", CultureInfo.InvariantCulture)} s — show it as written in its step";
        }

        var finale = visible.Where(f => f.Time >= target.Duration - FinaleSeconds).ToList();
        var always = finale.Count == 0 ? [] : finale.Select(f => f.Texts.Where(t => t.Role != "ticker").Select(t => Verbatim.Normalize(t.Text)).ToHashSet()).Aggregate((a, b) => { a.IntersectWith(b); return a; });
        var finaleText = string.Join(' ', always);
        if (brief.MainOffer?.Price is { } price && price.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ") is var priceText && !Squeeze(finaleText).Contains(Squeeze(priceText)))
            yield return $"finale: the offer price \"{priceText}\" must stay visible with its terms during the last {Number(FinaleSeconds)} s";
        if (brief.MainOffer?.Terms is { Length: > 0 } terms && Verbatim.Numbers(terms).Except(Verbatim.Numbers(finaleText)).ToList() is { Count: > 0 } missing)
            yield return $"finale: the offer terms \"{terms}\" must stay visible next to the price during the last {Number(FinaleSeconds)} s, shortened if needed but with every number; missing: {string.Join(", ", missing)}";

        var factsText = FactCheck.FactsText(facts);
        var steady = new Dictionary<string, (string Id, int Run)>();
        var reported = new HashSet<string>();
        foreach (var frame in visible)
        {
            var current = frame.Texts.Where(t => t.Id is not null).ToDictionary(t => $"{t.Id}\n{t.Text}", t => t.Id!);
            foreach (var key in steady.Keys.Except(current.Keys).ToList())
                steady.Remove(key);
            foreach (var (key, id) in current)
            {
                var runLength = steady.TryGetValue(key, out var s) ? s.Run + 1 : 1;
                steady[key] = (id, runLength);
                if (runLength != CompositionLinter.SustainedFrames || !reported.Add(key))
                    continue;
                foreach (var number in FactCheck.MissingNumbers(key[(id.Length + 1)..], factsText))
                    yield return $"#{id}: number {number} is not in the site facts, remove it or use a number from the facts";
            }
        }
    }

    static string AssetPath(SiteAsset a) => a.File.StartsWith("assets/") ? a.File : $"assets/{a.File}";

    static string Mime(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };

    static HashSet<string> Words(string text) =>
        [.. Verbatim.Normalize(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', ',', ':', ';', '!', '?', '"', '(', ')')).Where(w => w.Any(char.IsLetterOrDigit))];

    static string Squeeze(string text) => text.Replace(" ", "");

    static string Number(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"```(html|css|js|javascript)[^\S\n]*\n(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex CodeBlock();
}
