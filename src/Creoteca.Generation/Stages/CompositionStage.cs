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

namespace Creoteca.Generation.Stages;

public sealed record CompositionResult(string ProjectDirectory, Composition Composition);

public sealed partial class CompositionStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Composition";
    const double FinaleSeconds = 2;
    const double VisibleOpacity = 0.95;

    public async Task<StageResult<CompositionResult>> RunAsync(SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        var images = facts.Assets.Where(a => a.Kind is "image" or "svg").ToList();
        var safe = (Left: target.Width * target.SafeInsets.Left, Top: target.Height * target.SafeInsets.Top, Right: target.Width * (1 - target.SafeInsets.Right), Bottom: target.Height * (1 - target.SafeInsets.Bottom));
        var call = new StageCall(
            StageName,
            prompt ?? prompts.Latest("composition", "default"),
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
                ["assets"] = JsonSerializer.Serialize(images.Select(a => new { a.Id, Src = AssetPath(a), a.Role, a.Alt, a.Width, a.Height }), PromptJson.Options),
                ["palette"] = $"фон {facts.Colors.Background}, текст {facts.Colors.Text}, акцент {facts.Colors.Accent}",
                ["brand"] = facts.BrandName,
                ["format"] = target.Format,
                ["width"] = Number(target.Width),
                ["height"] = Number(target.Height),
                ["duration"] = Number(target.Duration),
                ["safe"] = $"x {Number(safe.Left)}–{Number(safe.Right)}, y {Number(safe.Top)}–{Number(safe.Bottom)}",
                ["minFont"] = Number(CompositionLinter.MinFontSize(target)),
            },
            model,
            new { sourceRun = sourceRunId, target, script, brief, facts },
            prompts.Latest("shared", "fix-code"),
            Temperature: 0.7,
            MaxOutputTokens: 24000,
            ReasoningEffort: "low");

        return await runner.RunAsync(
            call,
            (run, reply) => CheckAsync(run, reply, facts, brief, script, target, images),
            (run, result) =>
            {
                var json = result.Composition.ToJson();
                File.WriteAllText(Path.Combine(result.ProjectDirectory, "composition.json"), json);
                run.WriteFile("composition.json", json);
            });
    }

    static async Task<StageCheck<CompositionResult>> CheckAsync(RunStore.RunWriter run, string reply, SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, List<SiteAsset> images)
    {
        var blocks = CodeBlock().Matches(reply)
            .GroupBy(m => m.Groups[1].Value.ToLowerInvariant() == "javascript" ? "js" : m.Groups[1].Value.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.Last().Groups[2].Value.Trim());
        var missing = new[] { "html", "css", "js" }.Where(k => !blocks.ContainsKey(k)).ToList();
        if (missing.Count > 0)
            return new(null, [$"Response must contain three code blocks ```html, ```css and ```js; missing: {string.Join(", ", missing.Select(m => $"```{m}"))}"]);

        var composition = new Composition(target.Format, target.Duration, blocks["html"], blocks["css"], blocks["js"]);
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
        var errors = (await CompositionLinter.LintAsync(session, composition, frames)).Select(e => $"{e.Path}: {e.Code} {e.Message}").ToList();
        errors.AddRange(ContentErrors(facts, brief, script, target, frames));
        return new(new CompositionResult(project, composition), errors);
    }

    static IEnumerable<string> ContentErrors(SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> frames)
    {
        var visible = frames.Select(f => (f.Time, Texts: f.Texts.Where(t => t.Opacity >= VisibleOpacity).ToList())).ToList();
        if (script.FirstFrame is { } firstFrame && visible.Count > 0)
        {
            var opening = Verbatim.Normalize(string.Join(' ', visible[0].Texts.Select(t => t.Text)));
            if (!opening.Contains(Verbatim.Normalize(firstFrame.Text)))
                yield return $"0 s: the first frame text \"{firstFrame.Text}\" must be fully visible at 0 s without an entrance animation; now visible: \"{string.Join(" | ", visible[0].Texts.Select(t => t.Text))}\"";
        }

        var finale = visible.Where(f => f.Time >= target.Duration - FinaleSeconds).ToList();
        var always = finale.Count == 0 ? [] : finale.Select(f => f.Texts.Where(t => t.Role != "ticker").Select(t => Verbatim.Normalize(t.Text)).ToHashSet()).Aggregate((a, b) => { a.IntersectWith(b); return a; });
        var finaleText = string.Join(' ', always);
        var required = new List<(string What, string Text)> { ("brand", facts.BrandName) };
        if (brief.MainOffer?.Price is { } price)
            required.Add(("offer price", price.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ")));
        if (brief.ButtonText is { Length: > 0 } button)
            required.Add(("button", button));
        foreach (var (what, text) in required)
            if (!Squeeze(finaleText).Contains(Squeeze(Verbatim.Normalize(text))))
                yield return $"finale: the {what} \"{text}\" must stay visible during the last {Number(FinaleSeconds)} s together with the brand, the offer price and the button";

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

    static string Squeeze(string text) => text.Replace(" ", "");

    static string Number(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"```(html|css|js|javascript)[^\S\n]*\n(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex CodeBlock();
}
