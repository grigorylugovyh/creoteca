using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record BriefProduct(string Name, string Description);

public sealed record BriefOffer(string Text, decimal? Price, string? Currency, string? Terms = null);

public sealed record Avatar(string Who, string Situation, string MainPain, List<string> Hooks, string? HookStyle = null);

public sealed record CallToAction(string Action, string ButtonText, bool Required = false);

public sealed record BriefGap(string Gap, string Recommendation);

public sealed record BriefLead(string Benefit, string Proof, string Awareness);

public sealed record BriefStrength(string Fact, int Level);

public sealed record Brief(
    string? ProductName = null,
    string? Category = null,
    string? ValueProposition = null,
    string? Offer = null,
    List<string>? Audience = null,
    List<string>? Pains = null,
    List<string>? Benefits = null,
    List<string>? Proofs = null,
    string? Tone = null,
    string? Cta = null,
    List<string>? MustInclude = null,
    List<string>? Avoid = null,
    BriefProduct? Product = null,
    BriefOffer? MainOffer = null,
    Avatar? Avatar = null,
    CallToAction? CallToAction = null,
    List<string>? Facts = null,
    List<BriefGap>? Missing = null,
    BriefLead? Lead = null,
    List<BriefStrength>? Strengths = null)
{
    public bool IsV2 => Avatar is not null || Product is not null || CallToAction is not null;

    public string? ButtonText => CallToAction?.ButtonText ?? Cta;

    public string? RequiredCallToAction => CallToAction is { Required: true, ButtonText: { Length: > 0 } text } ? text : null;
}

public sealed record ConceptLine(string Text, bool Short);

public sealed record HeroObject(string Object, List<string> States);

public sealed record Concept(string Id, string Title, string Approach, string Hook, string Structure, string WhyItWorks, string? HookText = null, string? PainVisual = null, List<ConceptLine>? Lines = null, HeroObject? Hero = null);

public sealed record ConceptSet(List<Concept> Concepts);

public sealed record ScriptStep(string Id, string Goal, string ScreenText, string VisualIdea, List<string> Assets, string? Illustration, double Duration, string Emotion);

public sealed record FirstFrame(string Text, string Visual, string Pain);

public sealed record ScriptOffer(string Text, decimal? Price);

public sealed record VideoScript(
    string ConceptId,
    List<ScriptStep> Steps,
    string? Summary = null,
    string? Headline = null,
    FirstFrame? FirstFrame = null,
    ScriptOffer? Offer = null,
    string? WhyEffective = null);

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

    public static string FactsText(SiteFacts facts) => JsonSerializer.Serialize(facts with { Assets = [], SnapshotDirectory = "", Segments = null }, PromptJson.Options);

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

public sealed partial class BriefStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Brief";

    public const int MaxHookWords = 6;
    public const int MaxButtonText = 25;
    const int MinUnderstoodHooks = 2;
    const int MaxSourceText = 12_000;

    public async Task<StageResult<Brief>> RunAsync(SiteFacts facts, string sourceRunId, string model, PromptTemplate? prompt = null, string? segment = null)
    {
        prompt ??= prompts.Latest("brief", "default");
        var factsText = FactCheck.FactsText(facts);
        var source = SourceText(facts);
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["facts"] = factsText,
                ["source"] = source.Length > MaxSourceText ? source[..MaxSourceText] : source,
                ["segment"] = Segment(facts, segment) is { } chosen ? JsonSerializer.Serialize(chosen, PromptJson.Options) : "не выбран: выбери один сегмент сам",
            },
            model,
            new { sourceRun = sourceRunId, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.4,
            Schema: Schemas.Load(prompt.SchemaOr("brief")));
        return await runner.RunAsync(call, async (_, reply) =>
        {
            var check = Check(reply, facts, factsText, source);
            if (check.Errors.Count > 0 || check.Value?.Lead is null)
                return check;
            var failures = await new HookTest(runner, prompts).FailuresAsync(check.Value, model);
            var hooks = check.Value.Avatar!.Hooks;
            if (hooks.Count - failures.Count >= MinUnderstoodHooks)
                return check with { Value = check.Value with { Avatar = check.Value.Avatar with { Hooks = [.. hooks.Where((_, i) => failures.All(f => f.Index != i))] } } };
            return check with
            {
                Errors = [.. failures.Select(f => $"/avatar/hooks/{f.Index}: a viewer who knows nothing about the site reads \"{f.Reading.Hook}\" as \"{f.Reading.About}\", offer: \"{f.Reading.Offer}\" — {f.Verdict.Reason}; {(check.Value.Avatar.HookStyle == "product" ? "rewrite it as what is offered plus its strongest fact" : "rewrite it as a situation the viewer recognizes plus a promise that solves this very situation")}")],
            };
        });
    }

    public static AudienceSegment? Segment(SiteFacts facts, string? id) =>
        facts.Segments?.FirstOrDefault(s => s.Id == id)
        ?? facts.Segments?.OrderBy(s => s.Primary ? 0 : 1).ThenBy(s => s.Level).ThenBy(s => s.Proof.Any(char.IsDigit) ? 0 : 1).ThenBy(s => s.EntryPrice ?? decimal.MaxValue).FirstOrDefault();

    public static string SourceText(SiteFacts facts)
    {
        if (!string.IsNullOrWhiteSpace(facts.SourceText))
            return facts.SourceText;
        var snapshot = Path.Combine(facts.SnapshotDirectory, "snapshot.json");
        return File.Exists(snapshot) ? SiteSnapshot.Load(facts.SnapshotDirectory).Page.Text : "";
    }

    public static List<string> PriceConditions(SiteFacts facts, decimal price)
    {
        var number = price.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return [.. facts.Prices.Where(p => p.Value == price).Select(p => p.Label)
            .Concat(facts.Offers.Where(o => Verbatim.Numbers(o).Contains(number)))
            .Where(t => Condition().IsMatch(t))
            .Distinct()];
    }

    [GeneratedRegex(@"пробн|далее|затем|после|списан|подписк|первы[йеха]|\bот\s+\d|\*", RegexOptions.IgnoreCase)]
    private static partial Regex Condition();

    static StageCheck<Brief> Check(string reply, SiteFacts site, string facts, string source)
    {
        var parsed = JsonReply.Parse<Brief>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var brief = parsed.Value!;
        return new(brief, brief.IsV2 ? CheckV2(brief, site, facts, source) : CheckV1(brief, facts));
    }

    static List<string> CheckV2(Brief brief, SiteFacts site, string facts, string source)
    {
        var errors = new List<string>();
        void Required(string? value, string path)
        {
            if (string.IsNullOrWhiteSpace(value))
                errors.Add($"{path}: must not be empty");
            FactCheck.Check(value, path, facts, errors);
        }

        Required(brief.Product?.Name, "/product/name");
        Required(brief.Product?.Description, "/product/description");
        Required(brief.MainOffer?.Text, "/mainOffer/text");
        if (brief.MainOffer?.Price is { } price)
            FactCheck.Check(price.ToString(System.Globalization.CultureInfo.InvariantCulture), "/mainOffer/price", facts, errors);
        var haystack = Verbatim.Normalize($"{source}\n{facts}");
        if (brief.MainOffer is { Price: { } offered } offer && string.IsNullOrWhiteSpace(offer.Terms) && PriceConditions(site, offered) is { Count: > 0 } conditions)
            errors.Add($"/mainOffer/terms: the price {offered.ToString(System.Globalization.CultureInfo.InvariantCulture)} comes with conditions on the site: \"{string.Join("\" | \"", conditions)}\"; copy the conditions into terms word for word: a price shown without its conditions misleads the viewer, and the platform rejects the ad");
        if (brief.MainOffer?.Terms is { Length: > 0 } terms && !haystack.Contains(Verbatim.Normalize(terms)))
            errors.Add($"/mainOffer/terms: \"{terms}\" is not in the site text or user materials word for word; copy the conditions exactly");
        Required(brief.Avatar?.Who, "/avatar/who");
        var product = brief.Avatar?.HookStyle == "product";
        if (brief.Avatar?.HookStyle is { } style && style is not ("situation" or "product"))
            errors.Add($"/avatar/hookStyle: \"{style}\" must be \"situation\" or \"product\"");
        if (!product)
            Required(brief.Avatar?.MainPain, "/avatar/mainPain");
        var hooks = brief.Avatar?.Hooks ?? [];
        if (hooks.Count is < 2 or > 5)
            errors.Add($"/avatar/hooks: give 2..5 hooks, got {hooks.Count}");
        for (var i = 0; i < hooks.Count; i++)
        {
            if (QualityRules.Words(hooks[i]) > MaxHookWords)
                errors.Add($"/avatar/hooks/{i}: {QualityRules.Words(hooks[i])} words, keep the hook to {MaxHookWords} words so the viewer reads it at once");
            FactCheck.Check(hooks[i], $"/avatar/hooks/{i}", facts, errors);
            if (product && hooks[i].Contains('?'))
                errors.Add($"/avatar/hooks/{i}: \"{hooks[i]}\" asks about a problem, but hookStyle is product: name what is offered and its strongest fact, such as \"Стрижка и укладка за 60 минут\"");
        }
        Required(brief.CallToAction?.Action, "/callToAction/action");
        Required(brief.CallToAction?.ButtonText, "/callToAction/buttonText");
        if (brief.CallToAction?.ButtonText is { Length: > MaxButtonText } button)
            errors.Add($"/callToAction/buttonText: {button.Length} characters, limit is {MaxButtonText}");
        for (var i = 0; i < (brief.Benefits?.Count ?? 0); i++)
            FactCheck.Check(brief.Benefits![i], $"/benefits/{i}", facts, errors);

        for (var i = 0; i < (brief.Facts?.Count ?? 0); i++)
            if (!haystack.Contains(Verbatim.Normalize(brief.Facts![i])))
                errors.Add($"/facts/{i}: \"{brief.Facts[i]}\" is not in the site text or user materials word for word; copy the phrase exactly or remove it");
        for (var i = 0; i < (brief.Missing?.Count ?? 0); i++)
            if (string.IsNullOrWhiteSpace(brief.Missing![i].Gap) || string.IsNullOrWhiteSpace(brief.Missing[i].Recommendation))
                errors.Add($"/missing/{i}: needs both gap and recommendation");
        if (brief.Lead is { } lead)
        {
            if (string.IsNullOrWhiteSpace(lead.Benefit))
                errors.Add("/lead/benefit: name what the viewer gets");
            if (string.IsNullOrWhiteSpace(lead.Proof) || !haystack.Contains(Verbatim.Normalize(lead.Proof)))
                errors.Add($"/lead/proof: \"{lead.Proof}\" must be the strongest fact copied word for word from the site text or user materials");
            if (lead.Awareness is not ("aware" or "unaware"))
                errors.Add($"/lead/awareness: \"{lead.Awareness}\" must be \"aware\" or \"unaware\"");
        }
        var strengths = brief.Strengths ?? [];
        for (var i = 0; i < strengths.Count; i++)
        {
            if (strengths[i].Level is < 1 or > 3)
                errors.Add($"/strengths/{i}/level: {strengths[i].Level} is not a level, use 1 (what the viewer gets), 2 (how fast or how little effort) or 3 (how reliable the company is)");
            if (!haystack.Contains(Verbatim.Normalize(strengths[i].Fact ?? "")))
                errors.Add($"/strengths/{i}/fact: \"{strengths[i].Fact}\" is not in the site text or user materials word for word; copy the phrase exactly or remove it");
        }
        if (brief.Lead is { } chosen && strengths.Where(s => s.Level is >= 1 and <= 3).MinBy(s => s.Level) is { } strongest)
        {
            var level = strengths.FirstOrDefault(s => Verbatim.Normalize(s.Fact ?? "") == Verbatim.Normalize(chosen.Proof ?? ""))?.Level;
            if (level is null || level > strongest.Level)
                errors.Add($"/lead/proof: \"{chosen.Proof}\" is not the strongest ranked fact; take a level {strongest.Level} fact such as \"{strongest.Fact}\": what the viewer gets beats how fast, and both beat how reliable the company is");
        }
        return errors;
    }

    static List<string> CheckV1(Brief brief, string facts)
    {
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
        return errors;
    }
}

public static partial class Verbatim
{
    public static string Normalize(string text)
    {
        var lower = text.ToLowerInvariant().Replace('ё', 'е').Replace(' ', ' ');
        lower = Quotes().Replace(lower, "\"");
        lower = Dashes().Replace(lower, "-");
        return Spaces().Replace(lower, " ").Trim().TrimEnd('.', '!', ' ');
    }

    public static string Squeeze(string text) => text.Replace(" ", "").Replace(" ", "").Replace(" ", "");

    public static List<string> Numbers(string text) => [.. Number().Matches(text).Select(m => Squeeze(m.Value))];

    [GeneratedRegex(@"\d[\d   ]*\d|\d")]
    private static partial Regex Number();

    [GeneratedRegex("[«»“”„\"]")]
    private static partial Regex Quotes();

    [GeneratedRegex("[—–‑]")]
    private static partial Regex Dashes();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

public sealed class ConceptsStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Concepts";
    public const int Count = 3;

    public async Task<StageResult<ConceptSet>> RunAsync(SiteFacts facts, Brief brief, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        prompt ??= prompts.Latest("concepts", "default");
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["facts"] = FactCheck.FactsText(facts),
            },
            model,
            new { sourceRun = sourceRunId, brief, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.9,
            Schema: Schemas.Load(prompt.SchemaOr("concepts")));
        var factsText = FactCheck.FactsText(facts);
        return await runner.RunAsync(call, reply => Check(reply, factsText, brief));
    }

    public const int ShortSeconds = 15;
    const int LongSeconds = 30;
    const int MaxLineWords = 8;

    static StageCheck<ConceptSet> Check(string reply, string facts, Brief brief)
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
            if (concepts[i].HookText is { } hookText && QualityRules.Words(hookText) > BriefStage.MaxHookWords)
                errors.Add($"/concepts/{i}/hookText: {QualityRules.Words(hookText)} words, keep the first frame to {BriefStage.MaxHookWords} words");
            if (concepts[i].Lines is { } lines)
                CheckLines(lines, concepts[i], $"/concepts/{i}", facts, brief, errors);
            if (concepts[i].Hero is { } hero && (string.IsNullOrWhiteSpace(hero.Object) || (hero.States?.Count ?? 0) < 2))
                errors.Add($"/concepts/{i}/hero: name one object that carries the story and at least 2 states it goes through with the plot, such as a leaf: green, yellow, green again");
        }
        return new(parsed.Value, errors);
    }

    static void CheckLines(List<ConceptLine> lines, Concept concept, string path, string facts, Brief brief, List<string> errors)
    {
        var shown = lines.Where(l => l.Short).Select(l => l.Text).ToList();
        var lead = Verbatim.Numbers(brief.Lead?.Proof ?? "");
        bool Early(IEnumerable<string> texts) => texts.Take(2).Any(t => lead.Any(n => Verbatim.Squeeze(t).Contains(n)));
        if (lead.Count > 0 && (!Early(shown) || !Early(lines.Select(l => l.Text))))
            errors.Add($"{path}/lines: put the lead proof \"{brief.Lead!.Proof}\" with its number in the first two short lines: it is the strongest reason to watch");
        if (brief.MainOffer?.Terms is { Length: > 0 } terms && Verbatim.Numbers(terms).Except(shown.SelectMany(Verbatim.Numbers)).ToList() is { Count: > 0 } absent)
            errors.Add($"{path}/lines: the offer line must show the price conditions \"{terms}\" with every number; missing: {string.Join(", ", absent)}");
        if (brief.RequiredCallToAction is { } call && (shown.Count == 0 || !Verbatim.Normalize(shown[^1]).Contains(Verbatim.Normalize(call))))
            errors.Add($"{path}/lines: the brief requires a call to action, end the short lines with \"{call}\"");
        if (lines.Count is < 4 or > 9)
            errors.Add($"{path}/lines: give 4..9 screen lines, got {lines.Count}");
        for (var k = 0; k < lines.Count; k++)
        {
            if (QualityRules.Words(lines[k].Text) > MaxLineWords)
                errors.Add($"{path}/lines/{k}: {QualityRules.Words(lines[k].Text)} words, a screen line has at most {MaxLineWords}");
            FactCheck.Check(lines[k].Text, $"{path}/lines/{k}", facts, errors);
        }
        if (lines.Count > 0 && concept.HookText is { } hook && Verbatim.Normalize(lines[0].Text) != Verbatim.Normalize(hook))
            errors.Add($"{path}/lines/0: the first line is the first frame, it must be \"{hook}\"");
        if (lines.Count > 0 && !lines[0].Short)
            errors.Add($"{path}/lines/0: the first frame is in every version, mark it short");
        var shortNeeded = lines.Where(l => l.Short).Sum(l => QualityRules.BeatSeconds(l.Text));
        if (shortNeeded > ShortSeconds)
            errors.Add($"{path}/lines: the lines marked short need {QualityRules.Seconds(shortNeeded)} s to read, the {ShortSeconds} s version has {ShortSeconds}; mark fewer lines short or shorten them");
        var allNeeded = lines.Sum(l => QualityRules.BeatSeconds(l.Text));
        if (allNeeded > LongSeconds)
            errors.Add($"{path}/lines: all lines need {QualityRules.Seconds(allNeeded)} s to read, the {LongSeconds} s version has {LongSeconds}; drop or shorten lines");
    }

    public static List<string> LinesFor(Concept concept, int duration) =>
        [.. (concept.Lines ?? []).Where(l => duration > ShortSeconds || l.Short).Select(l => l.Text)];
}

public sealed partial class ScriptStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Script";
    public const int MaxScreenText = 90;
    static readonly string[] Goals = ["hook", "benefit", "pain", "solution", "ease", "proof", "offer", "cta"];

    public async Task<StageResult<VideoScript>> RunAsync(SiteFacts facts, Brief brief, Concept concept, int targetDuration, string sourceRunId, string model, PromptTemplate? prompt = null, string? wishes = null)
    {
        prompt ??= prompts.Latest("script", "default");
        var factsText = FactCheck.FactsText(facts);
        var assets = facts.Assets.Select(a => new { a.Id, a.Kind, a.Role, a.Alt, a.Description, a.Risk, a.Width, a.Height, a.Duration });
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["duration"] = targetDuration.ToString(),
                ["budget"] = string.Join("; ", Enumerable.Range(4, 5).Select(n => $"{n} шагов — до {(int)Math.Floor(QualityRules.WordsPerSecond * (targetDuration - QualityRules.TransitionSeconds * n))} слов")),
                ["concept"] = JsonSerializer.Serialize(concept, PromptJson.Options),
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["assets"] = JsonSerializer.Serialize(assets, PromptJson.Options),
                ["facts"] = factsText,
                ["wishes"] = string.IsNullOrWhiteSpace(wishes) ? "нет" : wishes,
            },
            model,
            new { sourceRun = sourceRunId, targetDuration, concept, brief, facts, wishes },
            prompts.Latest("shared", "fix"),
            Temperature: 0.7,
            Schema: Schemas.Load(prompt.SchemaOr("script")));
        return await runner.RunAsync(call, async (_, reply) =>
        {
            var check = Check(reply, facts, factsText, brief, concept, targetDuration);
            if (check.Errors.Count > 0 || brief.Lead is null)
                return check;
            var failures = await new ClaimCheck(runner, prompts).FailuresAsync(check.Value!, factsText, BriefStage.SourceText(facts), model);
            return check with { Errors = [.. failures.Select(f => $"/steps/{f.Index}/screenText: \"{f.Step.ScreenText}\" — {f.Claim.Reason}; keep to what the site says, do not add terms, schedules or promises")] };
        });
    }

    static void CheckSelling(VideoScript script, Brief brief, string factsText, List<string> errors)
    {
        var steps = script.Steps ?? [];
        foreach (var (value, path) in new[] { (script.Summary, "/summary"), (script.Headline, "/headline"), (script.WhyEffective, "/whyEffective"), (script.Offer?.Text, "/offer/text") })
            if (string.IsNullOrWhiteSpace(value))
                errors.Add($"{path}: must not be empty");
        if (script.Offer?.Price is { } price)
            FactCheck.Check(price.ToString(System.Globalization.CultureInfo.InvariantCulture), "/offer/price", factsText, errors);

        var first = script.FirstFrame!;
        if (QualityRules.Words(first.Text) > BriefStage.MaxHookWords)
            errors.Add($"/firstFrame/text: {QualityRules.Words(first.Text)} words, keep the first frame to {BriefStage.MaxHookWords} words");
        var hooks = brief.Avatar?.Hooks ?? [];
        if (hooks.Count > 0 && !hooks.Any(h => Similar(h, first.Text)))
            errors.Add($"/firstFrame/text: \"{first.Text}\" does not name the avatar's pain; use one of the brief hooks: {string.Join(" | ", hooks)}");
        if (steps.Count > 0 && (steps[0].Goal != "hook" || Verbatim.Normalize(steps[0].ScreenText) != Verbatim.Normalize(first.Text)))
            errors.Add($"/steps/0/screenText: the first step must be the hook and show the first frame text \"{first.Text}\" exactly");
        if (steps.Count > 0 && string.IsNullOrWhiteSpace(steps[0].Illustration) && steps[0].Assets is not { Count: > 0 })
            errors.Add("/steps/0/illustration: the first frame needs a picture of the pain: describe an illustration of the symptom or use a photo asset");

        var goals = steps.Select(s => s.Goal).ToList();
        var solution = goals.IndexOf("solution");
        var offer = goals.IndexOf("offer");
        if (brief.Lead is null && solution < 0)
            errors.Add("/steps: add a solution step that shows what we do about the pain");
        if (offer < 0)
            errors.Add("/steps: add an offer step with the main offer");
        else if (brief.Lead is null && solution > offer)
            errors.Add("/steps: the solution step must come before the offer step");
        if (brief.MainOffer?.Terms is { Length: > 0 } terms && offer >= 0 && Verbatim.Numbers(terms).Except(Verbatim.Numbers(steps[offer].ScreenText ?? "")).ToList() is { Count: > 0 } absent)
            errors.Add($"/steps/{offer}/screenText: the offer step must show the price conditions \"{terms}\" next to the price, shortened if needed but with every number; missing: {string.Join(", ", absent)}");
        var lead = Verbatim.Numbers(brief.Lead?.Proof ?? "");
        if (lead.Count > 0 && !steps.Take(2).Any(s => lead.Any(n => Verbatim.Squeeze(s.ScreenText ?? "").Contains(n))))
            errors.Add($"/steps: put the lead proof \"{brief.Lead!.Proof}\" in the first two steps: it is the strongest reason to watch, viewers leave in 3 seconds");
        if (brief.RequiredCallToAction is { } call && steps.Count > 0)
        {
            if (goals[^1] != "cta")
                errors.Add($"/steps/{steps.Count - 1}/goal: the brief requires a call to action, the last step must be the cta");
            if (!Verbatim.Normalize(steps[^1].ScreenText).Contains(Verbatim.Normalize(call)))
                errors.Add($"/steps/{steps.Count - 1}/screenText: end with the call to action \"{call}\" from the brief");
        }
    }

    static bool Similar(string a, string b)
    {
        static HashSet<string> Words(string text) =>
            Verbatim.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Trim('?', '!', ',', '.', '"'))
                .Where(w => w.Length >= 3)
                .ToHashSet();
        var (wa, wb) = (Words(a), Words(b));
        return wa.Count > 0 && wb.Count > 0 && wa.Intersect(wb).Count() * 2 >= Math.Min(wa.Count, wb.Count);
    }

    static StageCheck<VideoScript> Check(string reply, SiteFacts facts, string factsText, Brief brief, Concept concept, int target)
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
        if (ConceptsStage.LinesFor(concept, target) is { Count: > 0 } lines && !steps.Select(st => Verbatim.Normalize(st.ScreenText ?? "")).SequenceEqual(lines.Select(Verbatim.Normalize)))
            errors.Add($"/steps: the concept fixes what is on screen; make one step per line, in this order, with screenText exactly the line: {string.Join(" | ", lines)}");
        if (steps.Count is < 3 or > 12)
            errors.Add($"/steps: must contain 3..12 steps, got {steps.Count}");

        var total = steps.Sum(s => s.Duration);
        if (total < target * 0.7 || total > target * 1.3)
            errors.Add($"/steps: total duration {total:0.#} s does not fit the target {target} s, allowed {target * 0.7:0.#}..{target * 1.3:0.#} s");
        var needed = steps.Sum(s => QualityRules.BeatSeconds(s.ScreenText));
        if (needed > target)
            errors.Add($"/steps: on-screen text needs at least {QualityRules.Seconds(needed)} s ({steps.Sum(s => QualityRules.Words(s.ScreenText))} words at {QualityRules.WordsPerSecond} words per second plus {QualityRules.Seconds(QualityRules.TransitionSeconds)} s per step for the transition), the video lasts {target} s; shorten the texts or merge steps");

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
            else if (step.Duration < QualityRules.BeatSeconds(step.ScreenText) - QualityRules.Tolerance)
                errors.Add($"{path}/duration: {QualityRules.Words(step.ScreenText)} words of screenText need at least {QualityRules.Seconds(QualityRules.ReadingSeconds(step.ScreenText))} s to read plus {QualityRules.Seconds(QualityRules.TransitionSeconds)} s for the transition, got {QualityRules.Seconds(step.Duration)} s; make the text shorter or the step longer");
            for (var k = 0; k < (step.Assets?.Count ?? 0); k++)
                if (!assetIds.Contains(step.Assets![k]))
                    errors.Add($"{path}/assets/{k}: unknown asset '{step.Assets[k]}', use ids from the asset list");
        }
        if (script.FirstFrame is not null)
            CheckSelling(script, brief, factsText, errors);
        return new(script, errors);
    }

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+$")]
    private static partial Regex StepId();
}
