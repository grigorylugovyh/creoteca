using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record Brief(
    string ProductName,
    string Category,
    string ValueProposition,
    string? Offer,
    List<string> Audience,
    List<string> Pains,
    List<string> Benefits,
    List<string> Proofs,
    string Tone,
    string Cta,
    List<string> MustInclude,
    List<string> Avoid);

public sealed record Concept(string Id, string Title, string Approach, string Hook, string Structure, string WhyItWorks);

public sealed record ConceptSet(List<Concept> Concepts);

public sealed record ScriptStep(string Id, string Goal, string ScreenText, string VisualIdea, List<string> Assets, string? Illustration, double Duration, string Emotion);

public sealed record VideoScript(string ConceptId, List<ScriptStep> Steps);

public static partial class FactCheck
{
    const decimal SmallNumberLimit = 10;

    public static IReadOnlyList<string> MissingNumbers(string text, string facts)
    {
        var known = Numbers(facts).ToHashSet();
        return Numbers(text)
            .Where(n => decimal.TryParse(n, System.Globalization.CultureInfo.InvariantCulture, out var value) && value >= SmallNumberLimit && !known.Contains(n))
            .Distinct()
            .ToList();
    }

    public static string FactsText(SiteFacts facts) => JsonSerializer.Serialize(facts with { Assets = [], SnapshotDirectory = "" }, PromptJson.Options);

    public static void Check(string? text, string path, string facts, List<string> errors)
    {
        if (text is null)
            return;
        foreach (var number in MissingNumbers(text, facts))
            errors.Add($"{path}: number {number} is not in the site facts, remove it or use a number from the facts");
    }

    static IEnumerable<string> Numbers(string text) =>
        Number().Matches(text).Select(m => Separators().Replace(m.Value, "").Replace(',', '.'));

    [GeneratedRegex(@"\d{1,3}(?:[   ]\d{3})+(?:[.,]\d+)?|\d+(?:[.,]\d+)?")]
    private static partial Regex Number();

    [GeneratedRegex(@"[   ]")]
    private static partial Regex Separators();
}

public sealed class BriefStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Brief";

    public async Task<StageResult<Brief>> RunAsync(SiteFacts facts, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        var factsText = FactCheck.FactsText(facts);
        var call = new StageCall(
            StageName,
            prompt ?? prompts.Latest("brief", "default"),
            new Dictionary<string, string> { ["facts"] = factsText },
            model,
            new { sourceRun = sourceRunId, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.4,
            Schema: Schemas.Load("brief"));
        return await runner.RunAsync(call, reply => Check(reply, factsText));
    }

    static StageCheck<Brief> Check(string reply, string facts)
    {
        var parsed = JsonReply.Parse<Brief>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var brief = parsed.Value!;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(brief.ProductName))
            errors.Add("/productName: must not be empty");
        if (string.IsNullOrWhiteSpace(brief.Cta))
            errors.Add("/cta: must not be empty");
        FactCheck.Check(brief.ProductName, "/productName", facts, errors);
        FactCheck.Check(brief.ValueProposition, "/valueProposition", facts, errors);
        FactCheck.Check(brief.Offer, "/offer", facts, errors);
        FactCheck.Check(brief.Cta, "/cta", facts, errors);
        foreach (var (name, list) in new[] { ("audience", brief.Audience), ("pains", brief.Pains), ("benefits", brief.Benefits), ("proofs", brief.Proofs), ("mustInclude", brief.MustInclude) })
            for (var i = 0; i < (list?.Count ?? 0); i++)
                FactCheck.Check(list![i], $"/{name}/{i}", facts, errors);
        return new(brief, errors);
    }
}

public sealed class ConceptsStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Concepts";
    public const int Count = 3;

    public async Task<StageResult<ConceptSet>> RunAsync(SiteFacts facts, Brief brief, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        var call = new StageCall(
            StageName,
            prompt ?? prompts.Latest("concepts", "default"),
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["facts"] = FactCheck.FactsText(facts),
            },
            model,
            new { sourceRun = sourceRunId, brief, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.9,
            Schema: Schemas.Load("concepts"));
        return await runner.RunAsync(call, Check);
    }

    static StageCheck<ConceptSet> Check(string reply)
    {
        var parsed = JsonReply.Parse<ConceptSet>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var concepts = parsed.Value!.Concepts ?? [];
        var errors = new List<string>();
        if (concepts.Count != Count)
            errors.Add($"/concepts: must contain exactly {Count} concepts, got {concepts.Count}");
        for (var i = 0; i < concepts.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(concepts[i].Title))
                errors.Add($"/concepts/{i}/title: must not be empty");
            for (var j = 0; j < i; j++)
            {
                if (!string.IsNullOrWhiteSpace(concepts[i].Title) && string.Equals(concepts[i].Title.Trim(), concepts[j].Title?.Trim(), StringComparison.OrdinalIgnoreCase))
                    errors.Add($"/concepts/{i}/title: repeats concept {j}, concepts must be different ideas");
                if (concepts[i].Id == concepts[j].Id)
                    errors.Add($"/concepts/{i}/id: repeats concept {j}");
            }
            if (string.IsNullOrWhiteSpace(concepts[i].Hook))
                errors.Add($"/concepts/{i}/hook: must not be empty");
        }
        return new(parsed.Value, errors);
    }
}

public sealed partial class ScriptStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Script";
    public const int MaxScreenText = 90;
    static readonly string[] Goals = ["hook", "pain", "solution", "proof", "offer", "cta"];

    public async Task<StageResult<VideoScript>> RunAsync(SiteFacts facts, Brief brief, Concept concept, int targetDuration, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        var factsText = FactCheck.FactsText(facts);
        var assets = facts.Assets.Select(a => new { a.Id, a.Kind, a.Role, a.Alt, a.Width, a.Height, a.Duration });
        var call = new StageCall(
            StageName,
            prompt ?? prompts.Latest("script", "default"),
            new Dictionary<string, string>
            {
                ["duration"] = targetDuration.ToString(),
                ["concept"] = JsonSerializer.Serialize(concept, PromptJson.Options),
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["assets"] = JsonSerializer.Serialize(assets, PromptJson.Options),
                ["facts"] = factsText,
            },
            model,
            new { sourceRun = sourceRunId, targetDuration, concept, brief, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.7,
            Schema: Schemas.Load("script"));
        return await runner.RunAsync(call, reply => Check(reply, facts, factsText, concept, targetDuration));
    }

    static StageCheck<VideoScript> Check(string reply, SiteFacts facts, string factsText, Concept concept, int target)
    {
        var parsed = JsonReply.Parse<VideoScript>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var script = parsed.Value!;
        var steps = script.Steps ?? [];
        var assetIds = facts.Assets.Select(a => a.Id).ToHashSet();
        var errors = new List<string>();
        if (script.ConceptId != concept.Id)
            errors.Add($"/conceptId: must be \"{concept.Id}\"");
        if (steps.Count is < 3 or > 12)
            errors.Add($"/steps: must contain 3..12 steps, got {steps.Count}");

        var total = steps.Sum(s => s.Duration);
        if (total < target * 0.7 || total > target * 1.3)
            errors.Add($"/steps: total duration {total:0.#} s does not fit the target {target} s, allowed {target * 0.7:0.#}..{target * 1.3:0.#} s");

        var ids = new HashSet<string>();
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var path = $"/steps/{i}";
            if (string.IsNullOrWhiteSpace(step.Id) || !StepId().IsMatch(step.Id) || !ids.Add(step.Id))
                errors.Add($"{path}/id: must be unique like step-1");
            if (!Goals.Contains(step.Goal))
                errors.Add($"{path}/goal: must be one of {string.Join(", ", Goals)}");
            if (string.IsNullOrWhiteSpace(step.ScreenText))
                errors.Add($"{path}/screenText: must not be empty");
            else if (step.ScreenText.Length > MaxScreenText)
                errors.Add($"{path}/screenText: {step.ScreenText.Length} characters, limit is {MaxScreenText}");
            FactCheck.Check(step.ScreenText, $"{path}/screenText", factsText, errors);
            if (step.Duration is < 1 or > 10)
                errors.Add($"{path}/duration: must be 1..10 s");
            else if (QualityRules.TooShort(step.Duration, step.ScreenText, 0))
                errors.Add($"{path}/duration: {QualityRules.Words(step.ScreenText)} words of screenText need at least {QualityRules.Seconds(QualityRules.ReadingSeconds(step.ScreenText))} s to read, got {QualityRules.Seconds(step.Duration)} s; make the text shorter or the step longer");
            for (var k = 0; k < (step.Assets?.Count ?? 0); k++)
                if (!assetIds.Contains(step.Assets![k]))
                    errors.Add($"{path}/assets/{k}: unknown asset '{step.Assets[k]}', use ids from the asset list");
        }
        return new(script, errors);
    }

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+$")]
    private static partial Regex StepId();
}
