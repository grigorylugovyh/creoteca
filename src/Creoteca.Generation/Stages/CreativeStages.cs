using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record BriefProduct(string Name, string Description);

public sealed record BriefOffer(string Text, decimal? Price, string? Currency, string? Terms = null, string? Line = null);

public sealed record HookFact(string Fact, string Meaning);

public sealed record HookDraft(string Angle, string Text, string Stranger);

public sealed record HookWork(string Sells, string Moment, string Result, string Barrier, List<HookFact> Facts, List<HookDraft> Drafts, string Choice);

public sealed record Avatar(string Who, string Situation, string MainPain, List<string> Hooks, string? HookStyle = null, HookWork? HookWork = null);

public sealed record CallToAction(string Action, string ButtonText, bool Required = false);

public sealed record BriefGap(string Gap, string Recommendation);

public sealed record BriefLead(string Benefit, string Proof, string Awareness);

public sealed record BriefStrength(string Fact, int Level);

public sealed record BriefArgument(string Line, string Source, string Kind, int Level, string? Id = null);

public sealed record BriefContacts(string? Site, List<string> Phones, List<string> Emails, List<string> Socials)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> All => new[] { Site }.OfType<string>().Concat(Phones).Concat(Emails).Concat(Socials);

    public static BriefContacts From(SiteFacts facts) => new(
        Uri.TryCreate(facts.Url, UriKind.Absolute, out var url) && url.Scheme.StartsWith("http") ? (url.Host.StartsWith("www.") ? url.Host[4..] : url.Host) : null,
        [.. facts.Contacts.Select(Unlabeled).Where(c => Phone.IsMatch(c) && c.Count(char.IsDigit) >= 7)],
        [.. facts.Contacts.Select(c => Email.Match(c)).Where(m => m.Success).Select(m => m.Value)],
        [.. facts.Socials ?? []]);

    static readonly System.Text.RegularExpressions.Regex Phone = new(@"^\+?[0-9][0-9 ()\-‐–]*[0-9]$");

    static readonly System.Text.RegularExpressions.Regex Email = new(@"[^\s@:]+@[^\s@]+\.[^\s@]+");

    static string Unlabeled(string contact) => contact[(contact.IndexOf(':') + 1)..].Trim();
}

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
    List<BriefStrength>? Strengths = null,
    BriefContacts? Contacts = null,
    List<BriefArgument>? Arguments = null)
{
    public bool IsV2 => Avatar is not null || Product is not null || CallToAction is not null;

    public string? ButtonText => CallToAction?.ButtonText ?? Cta;

    public string? RequiredCallToAction => CallToAction is { Required: true, ButtonText: { Length: > 0 } text } ? text : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? OfferPrice => MainOffer is { Price: { } price } offer && (offer.Line is null || Shows(offer.Line, price)) ? price : null;

    public static bool Shows(string line, decimal price) =>
        Verbatim.Numbers(line).Contains(price.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
}

public sealed record ConceptLine(string Text, bool Short);

public sealed record HeroObject(string Object, List<string> States);

public sealed record HookScene(string Text, string Style, string Scene);

public sealed record Concept(string Id, string Title, string Approach, string Hook, string Structure, string WhyItWorks, string? HookText = null, string? PainVisual = null, List<ConceptLine>? Lines = null, HeroObject? Hero = null, string? Format = null, List<HookScene>? Hooks = null, List<SlotVisual>? Visuals = null);

public sealed record SlotVisual(int N, string Visual);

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

    public const int MaxButtonText = 25;
    public const int MaxArgumentWords = 8;

    static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));
    const int MinUnderstoodHooks = 2;
    const int MaxSourceText = 12_000;

    public async Task<StageResult<Brief>> RunAsync(SiteFacts facts, string sourceRunId, string model, PromptTemplate? prompt = null, string? segment = null, string? judgeModel = null)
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
                ["kinds"] = string.Join("\n", AdFormats.Kinds.Select(k => $"  - {k.Key} — {k.Value}")),
                ["maxWords"] = MaxArgumentWords.ToString(),
            },
            model,
            new { sourceRun = sourceRunId, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.4,
            Schema: Schemas.Load(prompt.SchemaOr("brief")));
        return await runner.RunAsync(call, async (_, reply) =>
        {
            var check = Check(reply, facts, factsText, source);
            if (check.Value is not null)
                check = check with { Value = check.Value with { Contacts = BriefContacts.From(facts), Arguments = check.Value.Arguments?.Select((a, i) => a with { Id = $"arg-{i + 1}" }).ToList() } };
            if (check.Value?.Lead is null || check.Value.Avatar?.Hooks is null)
                return check;
            var errors = check.Errors.ToList();
            var failures = await new HookTest(runner, prompts).FailuresAsync(check.Value, model);
            var hooks = check.Value.Avatar.Hooks;
            if (hooks.Count - failures.Count < MinUnderstoodHooks)
                errors.AddRange(failures.Select(f => $"/avatar/hooks/{f.Index}: a viewer who knows nothing about the site reads \"{f.Reading.Hook}\" as \"{f.Reading.About}\", offer: \"{f.Reading.Offer}\" — {f.Verdict.Reason}; take another draft that passes the stranger test or write a new one: name what is sold in the buyer's words with one strong fact, or a moment the site names with a promise that solves it"));
            var brief = check.Value with { Avatar = check.Value.Avatar with { Hooks = [.. hooks.Where((_, i) => failures.All(f => f.Index != i))] } };
            var claims = Claims(brief);
            var unsupported = await new ClaimCheck(runner, prompts).FailuresAsync(new VideoScript("brief", [.. claims.Select(c => c.Step)]), factsText, source, judgeModel ?? model);
            var invented = unsupported.Where(f => claims[f.Index].Path.StartsWith("/avatar/hooks/")).Select(f => claims[f.Index].Step.ScreenText).ToHashSet();
            if (brief.Avatar!.Hooks.Count - invented.Count >= MinUnderstoodHooks)
            {
                brief = brief with { Avatar = brief.Avatar with { Hooks = [.. brief.Avatar.Hooks.Where(h => !invented.Contains(h))] } };
                unsupported = [.. unsupported.Where(f => !claims[f.Index].Path.StartsWith("/avatar/hooks/"))];
            }
            errors.AddRange(unsupported.Select(f => $"{claims[f.Index].Path}: \"{f.Step.ScreenText}\" — {f.Claim.Reason}; say only what the site says, in its words if needed"));
            return check with { Value = brief, Errors = errors, Notes = Ended(brief, source, DateTime.Today.Year) };
        });
    }

    public static IReadOnlyList<string> Ended(Brief brief, string site, int year)
    {
        var offer = brief.MainOffer;
        if (offer is null)
            return [];
        var numbers = Verbatim.Numbers(string.Join(" ", offer.Text, offer.Line, offer.Terms)).Distinct().ToList();
        var sentences = SentenceEnd().Split(site).Append(string.Join(" ", offer.Text, offer.Line, offer.Terms));
        return [.. sentences
            .Where(s => numbers.Any(n => Verbatim.Numbers(s).Contains(n)))
            .SelectMany(s => Until().Matches(s))
            .Where(m => int.Parse(m.Groups["year"].Value) < year)
            .Select(m => m.Value)
            .Distinct()
            .Select(m => $"/mainOffer: the site says the offer runs «{m}», it may be over; check it with the business before running the video")];
    }

    [GeneratedRegex(@"(?<=(?:^|[\s(«])\p{L}{4,}[.!?]+|[!?]+)\s+(?=\p{Lu})|\n+")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\b(?:до|по)\s+(?:конца\s+)?(?:\d{1,2}(?:\.\d{1,2}\.|\s+\p{L}+\s+))?(?<year>(?:19|20)\d{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Until();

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

    static List<(string Path, ScriptStep Step)> Claims(Brief brief) =>
        [.. new[] { ("/mainOffer/text", "offer", brief.MainOffer?.Text), ("/mainOffer/line", "offer-line", brief.MainOffer?.Line) }
            .Concat((brief.Avatar?.Hooks ?? []).Select((h, i) => ($"/avatar/hooks/{i}", $"hook-{i + 1}", (string?)h)))
            .Concat((brief.Benefits ?? []).Select((b, i) => ($"/benefits/{i}", $"benefit-{i + 1}", (string?)b)))
            .Concat((brief.Arguments ?? []).Select((a, i) => ($"/arguments/{i}/line", $"argument-{i + 1}", (string?)a.Line)))
            .Where(x => !string.IsNullOrWhiteSpace(x.Item3))
            .Select(x => (x.Item1, new ScriptStep(x.Item2, "claim", x.Item3!, "", [], null, 0, "")))];

    public static string Markup(SiteFacts site)
    {
        static string Money(decimal value, string? currency) =>
            value.ToString("#,0.##", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = " ", NumberDecimalSeparator = "," }) + (currency is null or "RUB" ? " ₽" : $" {currency}");
        var lines = site.Prices.Select(p => $"{p.Label}: {Money(p.Value, p.Currency)}").ToList();
        if (site.Product is { } product)
        {
            if (product.Price is { } price)
                lines.Add($"{product.Name}: {Money(price, product.Currency)}");
            if (product.Rating is { } rating)
                lines.Add($"{rating.ToString(System.Globalization.CultureInfo.GetCultureInfo("ru-RU"))} из 5");
        }
        return string.Join("\n", lines);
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
        var haystack = Verbatim.Normalize($"{source}\n{facts}\n{Markup(site)}");
        if (brief.MainOffer is { Price: { } offered } offer && string.IsNullOrWhiteSpace(offer.Terms) && PriceConditions(site, offered) is { Count: > 0 } conditions)
            errors.Add($"/mainOffer/terms: the price {offered.ToString(System.Globalization.CultureInfo.InvariantCulture)} comes with conditions on the site: \"{string.Join("\" | \"", conditions)}\"; copy the conditions into terms word for word: a price shown without its conditions misleads the viewer, and the platform rejects the ad");
        if (brief.MainOffer?.Terms is { Length: > 0 } terms && !Verbatim.Found(haystack, terms))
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
            FactCheck.Check(hooks[i], $"/avatar/hooks/{i}", facts, errors);
        Required(brief.CallToAction?.Action, "/callToAction/action");
        Required(brief.CallToAction?.ButtonText, "/callToAction/buttonText");
        if (brief.CallToAction?.ButtonText is { Length: > MaxButtonText } button)
            errors.Add($"/callToAction/buttonText: {button.Length} characters, limit is {MaxButtonText}");
        for (var i = 0; i < (brief.Benefits?.Count ?? 0); i++)
            FactCheck.Check(brief.Benefits![i], $"/benefits/{i}", facts, errors);

        for (var i = 0; i < (brief.Facts?.Count ?? 0); i++)
            if (!Verbatim.Found(haystack, brief.Facts![i]))
                errors.Add($"/facts/{i}: \"{brief.Facts[i]}\" is not in the site text or user materials word for word; copy the phrase exactly or remove it");
        for (var i = 0; i < (brief.Missing?.Count ?? 0); i++)
            if (string.IsNullOrWhiteSpace(brief.Missing![i].Gap) || string.IsNullOrWhiteSpace(brief.Missing[i].Recommendation))
                errors.Add($"/missing/{i}: needs both gap and recommendation");
        if (brief.Lead is { } lead)
        {
            if (string.IsNullOrWhiteSpace(lead.Benefit))
                errors.Add("/lead/benefit: name what the viewer gets");
            if (string.IsNullOrWhiteSpace(lead.Proof) || !Verbatim.Found(haystack, lead.Proof))
                errors.Add($"/lead/proof: \"{lead.Proof}\" must be the strongest fact copied word for word from the site text or user materials");
            if (lead.Awareness is not ("aware" or "unaware"))
                errors.Add($"/lead/awareness: \"{lead.Awareness}\" must be \"aware\" or \"unaware\"");
        }
        var strengths = brief.Strengths ?? [];
        for (var i = 0; i < strengths.Count; i++)
        {
            if (strengths[i].Level is < 1 or > 3)
                errors.Add($"/strengths/{i}/level: {strengths[i].Level} is not a level, use 1 (what the viewer gets), 2 (how fast or how little effort) or 3 (how reliable the company is)");
            if (!Verbatim.Found(haystack, strengths[i].Fact ?? ""))
                errors.Add($"/strengths/{i}/fact: \"{strengths[i].Fact}\" is not in the site text or user materials word for word; copy the phrase exactly or remove it");
        }
        var arguments = brief.Arguments ?? [];
        if (brief.MainOffer?.Line is { } offerLine)
        {
            if (string.IsNullOrWhiteSpace(offerLine) || Words(offerLine) > MaxArgumentWords)
                errors.Add($"/mainOffer/line: \"{offerLine}\" has {Words(offerLine)} words; the offer on screen is one short line of at most {MaxArgumentWords} words");
            else if (arguments.Any(a => Verbatim.Normalize(a.Line ?? "") == Verbatim.Normalize(offerLine)))
                errors.Add($"/mainOffer/line: \"{offerLine}\" repeats an argument; the offer says what to do or get now, the arguments prove it");
            FactCheck.Check(offerLine, "/mainOffer/line", facts, errors);
        }
        var lines = new HashSet<string>();
        for (var i = 0; i < arguments.Count; i++)
        {
            var a = arguments[i];
            var path = $"/arguments/{i}";
            if (string.IsNullOrWhiteSpace(a.Line))
                errors.Add($"{path}/line: must not be empty");
            else if (Words(a.Line) > MaxArgumentWords)
                errors.Add($"{path}/line: \"{a.Line}\" has {Words(a.Line)} words; a screen line keeps one thought in at most {MaxArgumentWords} words");
            else if (!lines.Add(Verbatim.Normalize(a.Line)))
                errors.Add($"{path}/line: \"{a.Line}\" repeats another argument; one argument is one thought, merge them");
            FactCheck.Check(a.Line, $"{path}/line", facts, errors);
            if (string.IsNullOrWhiteSpace(a.Source) || !Verbatim.Found(haystack, a.Source))
                errors.Add($"{path}/source: \"{a.Source}\" is not in the site text or user materials word for word; copy the phrase the argument rests on exactly");
            if (!AdFormats.Kinds.ContainsKey(a.Kind ?? ""))
                errors.Add($"{path}/kind: \"{a.Kind}\" is not one of: {string.Join(", ", AdFormats.Kinds.Keys)}");
            if (a.Level is < 1 or > 3)
                errors.Add($"{path}/level: {a.Level} is not a level, use 1 (what the viewer gets), 2 (how fast or how little effort) or 3 (how reliable the company is)");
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

    public static bool Found(string text, string phrase) => Bare(Normalize(text)).Contains(Bare(Normalize(phrase)));

    static string Bare(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not (' ' or ' ' or ' ')));

    public static List<string> Numbers(string text) => [.. Number().Matches(text).Select(m => Squeeze(m.Value))];

    [GeneratedRegex(@"(?<!\p{L})(?:\d[\d   ]*\d|\d)(?!\p{L})")]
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
    public const int HookCount = 3;

    public async Task<StageResult<ConceptSet>> RunAsync(SiteFacts facts, Brief brief, string sourceRunId, string model, PromptTemplate? prompt = null, string? judgeModel = null)
    {
        prompt ??= prompts.Latest("concepts", "default");
        var timelines = brief.Arguments is { Count: > 0 } ? Timeline.BuildAll(brief, AdFormats.Default) : null;
        var fitting = timelines?.Where(t => t.Fits15).ToList();
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["facts"] = FactCheck.FactsText(facts),
                ["formats"] = fitting is null ? prompts.Latest("shared", "formats").Body : AdFormats.Catalog(AdFormats.Default, fitting.Select(t => t.Format)),
                ["timelines"] = timelines is null ? "" : Timelines(timelines),
            },
            model,
            new { sourceRun = sourceRunId, brief, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.9,
            Schema: Schemas.Load(prompt.SchemaOr("concepts")));
        var factsText = FactCheck.FactsText(facts);
        var formats = DeviceCatalog.Parse(prompts.Latest("shared", "formats").Body);
        return await runner.RunAsync(call, async (_, reply) =>
        {
            var check = Check(reply, factsText, brief, formats);
            if (check.Value is not null && fitting is not null)
                check = check with { Errors = [.. check.Errors, .. TimelineErrors(check.Value.Concepts ?? [], fitting)] };
            if (check.Errors.Count > 0)
                return check;
            var claims = Claims(check.Value!.Concepts, brief.Avatar?.Hooks ?? []);
            if (claims.Count == 0)
                return check;
            var failures = await new ClaimCheck(runner, prompts).FailuresAsync(new VideoScript("concepts", [.. claims.Select(c => c.Step)]), factsText, BriefStage.SourceText(facts), judgeModel ?? model);
            return check with { Errors = [.. failures.Select(f => $"{claims[f.Index].Path}: \"{f.Step.ScreenText}\" — {f.Claim.Reason}; keep to what the site says, do not add terms, schedules or promises")] };
        });
    }

    static bool BriefHook(IReadOnlyList<string> briefHooks, string text) => briefHooks.Any(h => Verbatim.Normalize(h) == Verbatim.Normalize(text));

    static List<(string Path, ScriptStep Step)> Claims(List<Concept> concepts, IReadOnlyList<string> briefHooks) =>
        [.. concepts.SelectMany((c, i) =>
            (c.Lines ?? []).Select((l, k) => ($"/concepts/{i}/lines/{k}", $"{c.Id}/line-{k + 1}", l.Text))
            .Concat((c.Hooks ?? []).Select((h, k) => ($"/concepts/{i}/hooks/{k}/text", $"{c.Id}/hook-{k + 1}", h.Text)).Where(h => !BriefHook(briefHooks, h.Item3))))
            .Select(x => (x.Item1, new ScriptStep(x.Item2, "claim", x.Item3, "", [], null, 0, "")))];

    public const int ShortSeconds = 15;

    public static string Timelines(IReadOnlyList<FormatTimeline> timelines)
    {
        var text = new StringBuilder();
        foreach (var t in timelines)
        {
            if (!t.Fits15)
            {
                text.AppendLine($"{t.Format}: не подходит — {t.Unfit ?? (t.Missing15.Count > 0 ? $"нет доводов для {string.Join(", ", t.Missing15.Select(m => $"«{m}»"))}" : t.Slow)}");
                continue;
            }
            text.AppendLine($"### {t.Format} — {(t.Fits30 ? "15 и 30 с" : $"только 15 с: нет доводов для {string.Join(", ", t.Missing30.Select(m => $"«{m}»"))}")}");
            foreach (var (slot, n) in Timeline.Numbered(t).Select((s, i) => (s, i + 1)))
                text.AppendLine(slot.Slot.Role switch
                {
                    "hook" => $"{n}. хук — сцена-хук, строку хука даёшь ты",
                    "offer" => $"{n}. оффер «{slot.Line}» и бренд",
                    _ => $"{n}. «{slot.Line}» — {slot.Slot.What}{(slot.Slot.Only30 ? " (только 30 с)" : "")}",
                });
        }
        return text.ToString().TrimEnd();
    }

    static IEnumerable<string> TimelineErrors(List<Concept> concepts, List<FormatTimeline> fitting)
    {
        for (var i = 0; i < concepts.Count; i++)
        {
            var c = concepts[i];
            var timeline = fitting.FirstOrDefault(t => t.Format == c.Format);
            if (timeline is null)
            {
                yield return $"/concepts/{i}/format: \"{c.Format}\" does not fit this brief, use one of: {string.Join(", ", fitting.Select(t => t.Format))}";
                continue;
            }
            if (fitting.Count >= Count && concepts.Take(i).Any(o => o.Format == c.Format))
                yield return $"/concepts/{i}/format: \"{c.Format}\" is used by another idea; three ideas take three different formats";
            var expected = Enumerable.Range(1, Timeline.Numbered(timeline).Count).ToList();
            var given = (c.Visuals ?? []).Where(v => !string.IsNullOrWhiteSpace(v.Visual)).Select(v => v.N).Order().ToList();
            if (!given.SequenceEqual(expected))
                yield return $"/concepts/{i}/visuals: give one visual for every numbered line of the {c.Format} timeline, n from 1 to {expected.Count}; missing: {string.Join(", ", expected.Except(given))}{(given.Except(expected).Any() ? $", unknown: {string.Join(", ", given.Except(expected))}" : "")}";
        }
    }

    static StageCheck<ConceptSet> Check(string reply, string facts, Brief brief, IReadOnlyDictionary<string, string> formats)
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
                if (concepts[i].Id == concepts[j].Id)
                    errors.Add($"/concepts/{i}/id: repeats concept {j}");
            if (concepts[i].Visuals is null && string.IsNullOrWhiteSpace(concepts[i].Hook))
                errors.Add($"/concepts/{i}/hook: must not be empty");
            if (concepts[i].Format is { } format && !formats.ContainsKey(format))
                errors.Add($"/concepts/{i}/format: \"{format}\" is not in the format library, use one of: {string.Join(", ", formats.Keys)}");
            if (concepts[i].Hooks is { } hooks)
                CheckHooks(hooks, $"/concepts/{i}/hooks", brief.Avatar?.Hooks ?? [], errors);
            if (concepts[i].Visuals is null && concepts[i].Lines is { Count: < 4 or > 9 } few)
                errors.Add($"/concepts/{i}/lines: give 4–9 screen lines, got {few.Count}");
            else if (concepts[i].Lines is { } lines)
                CheckLines(lines, $"/concepts/{i}", facts, brief, errors);
            if (concepts[i].Hero is { } hero && (string.IsNullOrWhiteSpace(hero.Object) || hero.States is not { Count: >= 2 and <= 4 }))
                errors.Add($"/concepts/{i}/hero: name the main object and give 2–4 of its states");
        }
        return new(parsed.Value, errors);
    }

    static void CheckHooks(List<HookScene> hooks, string path, List<string> briefHooks, List<string> errors)
    {
        if (briefHooks.Count == 0)
        {
            if (hooks.Count != HookCount)
                errors.Add($"{path}: give {HookCount} hook scenes, got {hooks.Count}");
            return;
        }
        var expected = Math.Min(HookCount, briefHooks.Count);
        if (hooks.Count != expected)
            errors.Add($"{path}: give {expected} hook scenes with different hooks of the brief, got {hooks.Count}");
        for (var k = 0; k < hooks.Count; k++)
            if (!BriefHook(briefHooks, hooks[k].Text))
                errors.Add($"{path}/{k}/text: \"{hooks[k].Text}\" is not a hook of the brief; the hooks are written and checked in the brief, take one of them word for word: {string.Join(" | ", briefHooks)}");
            else if (hooks.Take(k).Any(h => Verbatim.Normalize(h.Text) == Verbatim.Normalize(hooks[k].Text)))
                errors.Add($"{path}/{k}/text: \"{hooks[k].Text}\" repeats another hook of this idea; take different hooks of the brief");
    }

    static void CheckLines(List<ConceptLine> lines, string path, string facts, Brief brief, List<string> errors)
    {
        var shown = lines.Where(l => l.Short).Select(l => l.Text).ToList();
        if (brief.MainOffer?.Terms is { Length: > 0 } terms && Verbatim.Numbers(terms).Except(shown.SelectMany(Verbatim.Numbers)).ToList() is { Count: > 0 } absent)
            errors.Add($"{path}/lines: the offer line must show the price conditions \"{terms}\" with every number; missing: {string.Join(", ", absent)}");
        if (brief.RequiredCallToAction is { } call && (shown.Count == 0 || !Verbatim.Normalize(shown[^1]).Contains(Verbatim.Normalize(call))))
            errors.Add($"{path}/lines: the brief requires a call to action, end the short lines with \"{call}\"");
        for (var k = 0; k < lines.Count; k++)
            FactCheck.Check(lines[k].Text, $"{path}/lines/{k}", facts, errors);
    }

    public static List<string> LinesFor(Concept concept, int duration) =>
        [.. (concept.Lines ?? []).Where(l => duration > ShortSeconds || l.Short).Select(l => l.Text)];
}

public sealed partial class ScriptStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Script";
    public const int MaxScreenText = 90;
    static readonly string[] Goals = ["hook", "benefit", "pain", "solution", "ease", "proof", "offer", "cta"];

    public static (VideoScript Script, Concept Concept) FromTimeline(Brief brief, Concept concept, FormatTimeline timeline, int hook = 0)
    {
        var chosen = concept.Hooks is { Count: > 0 } hooks ? hooks[Math.Clamp(hook, 0, hooks.Count - 1)] : null;
        var seen = Timeline.Numbered(timeline).Select((s, i) => (s.Slot.Role, s.Line, Visual: (concept.Visuals ?? []).FirstOrDefault(v => v.N == i + 1)?.Visual ?? "")).ToList();
        if (chosen is not null && AdFormats.Default.FirstOrDefault(f => f.Id == timeline.Format) is { } format)
            timeline = Timeline.Build(brief, format, chosen.Text);
        var slots = Timeline.Numbered(timeline);
        var visuals = slots.Select((s, i) => (N: i + 1, Visual: seen.FirstOrDefault(o => s.Slot.Role == "body" ? o.Line == s.Line : o.Role == s.Slot.Role).Visual ?? s.Slot.What ?? "")).ToDictionary(x => x.N, x => x.Visual);
        var steps = slots.Select((slot, i) =>
        {
            var n = i + 1;
            var visual = visuals.GetValueOrDefault(n, "");
            var (goal, text) = slot.Slot.Role switch
            {
                "hook" => ("hook", chosen?.Text ?? slot.Line!),
                "offer" => ("offer", slot.Line!),
                _ => (slot.Argument?.Kind switch { "result" => "benefit", "ease" => "ease", "how" => "solution", _ => "proof" }, slot.Line!),
            };
            if (slot.Slot.Role == "hook" && chosen is not null)
                visual = $"{visual} Сцена-хук: {chosen.Scene}".Trim();
            var seconds = slot.Slot.Role == "hook" ? DirectionStage.MinHookSeconds : QualityRules.BeatSeconds(QualityRules.Words(text));
            return new ScriptStep($"step-{n}", goal, text, visual, [], null, seconds, "");
        }).ToList();
        var lines = steps.Select((s, i) => new ConceptLine(s.ScreenText, !slots[i].Slot.Only30)).ToList();
        var script = new VideoScript(concept.Id, steps, concept.Approach, concept.Title, null, new ScriptOffer(brief.MainOffer?.Line ?? brief.MainOffer?.Text ?? "", brief.OfferPrice), concept.WhyItWorks);
        return (script, concept with { Lines = lines, HookText = chosen?.Text });
    }

    public async Task<StageResult<VideoScript>> RunAsync(SiteFacts facts, Brief brief, Concept concept, int targetDuration, string sourceRunId, string model, PromptTemplate? prompt = null, string? wishes = null, string? judgeModel = null)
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
                ["adFormat"] = concept.Format is { } format ? DeviceCatalog.Sections(prompts.Latest("shared", "formats").Body, [format]) : "не задан",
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
            var verified = (concept.Lines ?? []).Select(l => Verbatim.Normalize(l.Text)).ToHashSet();
            var judged = check.Value!.Steps.Select((step, i) => (step, i)).Where(x => !verified.Contains(Verbatim.Normalize(x.step.ScreenText ?? ""))).ToList();
            var failures = await new ClaimCheck(runner, prompts).FailuresAsync(check.Value with { Steps = [.. judged.Select(x => x.step)] }, factsText, BriefStage.SourceText(facts), judgeModel ?? model);
            return check with { Errors = [.. failures.Select(f => $"/steps/{judged[f.Index].i}/screenText: \"{f.Step.ScreenText}\" — {f.Claim.Reason}; keep to what the site says, do not add terms, schedules or promises")] };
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

        var goals = steps.Select(s => s.Goal).ToList();
        var offer = goals.IndexOf("offer");
        if (offer < 0)
            errors.Add("/steps: add an offer step with the main offer");
        if (brief.MainOffer?.Terms is { Length: > 0 } terms && offer >= 0 && Verbatim.Numbers(terms).Except(Verbatim.Numbers($"{steps[offer].ScreenText} {(offer + 1 < steps.Count ? steps[offer + 1].ScreenText : "")}")).ToList() is { Count: > 0 } absent)
            errors.Add($"/steps/{offer}/screenText: the offer step or the step right after it must show the price conditions \"{terms}\" next to the price, shortened if needed but with every number; missing: {string.Join(", ", absent)}");
        if (brief.RequiredCallToAction is { } call && steps.Count > 0)
        {
            if (goals[^1] != "cta")
                errors.Add($"/steps/{steps.Count - 1}/goal: the brief requires a call to action, the last step must be the cta");
            if (!Verbatim.Normalize(steps[^1].ScreenText).Contains(Verbatim.Normalize(call)))
                errors.Add($"/steps/{steps.Count - 1}/screenText: end with the call to action \"{call}\" from the brief");
        }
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
