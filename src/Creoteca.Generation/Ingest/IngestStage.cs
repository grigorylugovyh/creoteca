using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Ingest;

public sealed partial class IngestStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Ingest";
    const int MaxPromptText = 12_000;
    const int MinPageText = 400;
    const int MaxSegments = 5;

    static string Truncate(string text, int length) => text.Length > length ? text[..length] + "…" : text;

    sealed record Draft(
        string PageType,
        string BrandName,
        string Language,
        string? ValueProposition,
        List<string> Offers,
        List<string> Benefits,
        List<string> Audience,
        string? Tone,
        List<SitePrice> Prices,
        DraftProduct? Product,
        List<string> Contacts,
        SitePalette Palette,
        List<AudienceSegment>? Segments = null,
        List<SiteFigure>? Figures = null);

    sealed record DraftProduct(string? Name, decimal? Price, decimal? OldPrice, string? Currency, List<string> Features);

    public async Task<StageResult<SiteFacts>> RunAsync(SiteSnapshot snapshot, string model, PromptTemplate? prompt = null, string? materials = null)
    {
        prompt ??= prompts.Latest("ingest", "default");
        var page = snapshot.Page;
        if (page.Product is null && page.Headings.Count == 0 && page.Text.Length < MinPageText)
            return new(null, false, "", 0,
                [$"Page looks blocked or empty ({page.Text.Length} characters, no headings): \"{Truncate(page.Text, 160)}\". The site may refuse automated browsers; save the page from a regular browser and ingest the saved snapshot."]);
        var facts = new
        {
            url = snapshot.FinalUrl,
            page.Title,
            page.Description,
            page.Language,
            page.Headings,
            page.Ctas,
            productMarkup = page.Product,
            colorCandidates = new[] { snapshot.Colors.Background, snapshot.Colors.Text, snapshot.Colors.Header, page.ThemeColor }
                .Concat(snapshot.Colors.Candidates).OfType<string>().Distinct(),
            images = snapshot.Assets.Where(a => a.Kind != "video").Select(a => new { a.Id, a.Role, a.Alt, a.Description, a.Width, a.Height }),
            videos = snapshot.Assets.Where(a => a.Kind == "video").Select(a => new { a.Id, a.Duration }),
        };
        var text = page.Text.Length > MaxPromptText ? page.Text[..MaxPromptText] : page.Text;

        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["facts"] = JsonSerializer.Serialize(facts, PromptJson.Options),
                ["text"] = text,
                ["materials"] = string.IsNullOrWhiteSpace(materials) ? "нет" : materials,
            },
            model,
            new { snapshot = snapshot.Directory, url = snapshot.Url, materials },
            prompts.Latest("shared", "fix"),
            Temperature: 0.2,
            Schema: Schemas.Load(prompt.SchemaOr("ingest-draft")));

        var sourceText = string.IsNullOrWhiteSpace(materials) ? page.Text : $"{page.Text}\n\nМатериалы пользователя:\n{materials}";
        return await runner.RunAsync(call, reply => Check(reply, snapshot, sourceText));
    }

    static StageCheck<SiteFacts> Check(string reply, SiteSnapshot snapshot, string sourceText)
    {
        var parsed = JsonReply.Parse<Draft>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var draft = parsed.Value!;
        var errors = new List<string>();
        if (draft.PageType is not ("landing" or "product"))
            errors.Add($"/pageType: must be \"landing\" or \"product\", got \"{draft.PageType}\"");
        if (string.IsNullOrWhiteSpace(draft.BrandName))
            errors.Add("/brandName: must not be empty");
        foreach (var (name, value) in new[] { ("background", draft.Palette?.Background), ("text", draft.Palette?.Text), ("accent", draft.Palette?.Accent) })
            if (value is null || !HexColor().IsMatch(value))
                errors.Add($"/palette/{name}: must be a color like #RRGGBB, got \"{value}\"");
        if (draft.Palette is { } p && new[] { p.Background, p.Text, p.Accent }.All(c => c is not null && HexColor().IsMatch(c)))
        {
            var text = QualityRules.Contrast(p.Text, p.Background);
            if (text < QualityRules.MinTextContrast)
                errors.Add($"/palette/text: contrast with background is {text.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}:1, needs at least 4.5:1");
            var accent = QualityRules.Contrast(p.Accent, p.Background);
            if (accent < QualityRules.MinAccentContrast)
                errors.Add($"/palette/accent: contrast with background is {accent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}:1, buttons need at least 3:1");
        }
        for (var i = 0; i < (draft.Prices?.Count ?? 0); i++)
            if (draft.Prices![i].Value <= 0)
                errors.Add($"/prices/{i}/value: must be a positive number");
        var segments = draft.Segments ?? [];
        if (segments.Count > MaxSegments)
            errors.Add($"/segments: keep the {MaxSegments} largest audiences, got {segments.Count}");
        if (segments.Count > 0 && segments.Count(s => s.Primary) != 1)
            errors.Add($"/segments: mark exactly one segment as primary, the buyers the first screen and the main offer speak to, got {segments.Count(s => s.Primary)}");
        var haystack = Verbatim.Normalize(sourceText);
        for (var i = 0; i < segments.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(segments[i].Who) || string.IsNullOrWhiteSpace(segments[i].Situation))
                errors.Add($"/segments/{i}: who and situation must not be empty");
            if (segments.Take(i).Any(s => s.Id == segments[i].Id))
                errors.Add($"/segments/{i}/id: \"{segments[i].Id}\" repeats, use segment-1, segment-2 and so on");
            if (segments[i].Level is < 1 or > 3)
                errors.Add($"/segments/{i}/level: {segments[i].Level} is not a level, use 1 (what the viewer gets), 2 (how fast or how little effort) or 3 (how reliable the company is)");
            if (segments[i].EntryPrice is { } entry && FactCheck.MissingNumbers(entry.ToString(System.Globalization.CultureInfo.InvariantCulture), sourceText).Count > 0)
                errors.Add($"/segments/{i}/entryPrice: {entry} is not on the page; give the price of the first step for this audience from the page or null");
            if (!haystack.Contains(Verbatim.Normalize(segments[i].Proof ?? "")))
                errors.Add($"/segments/{i}/proof: \"{segments[i].Proof}\" is not on the page word for word; copy the strongest argument for this audience exactly");
        }

        var figures = draft.Figures ?? [];
        for (var i = 0; i < figures.Count; i++)
        {
            var figure = figures[i];
            if (figure.Kind is not ("price" or "amount" or "percent" or "range"))
                errors.Add($"/figures/{i}/kind: \"{figure.Kind}\" must be price, amount, percent or range");
            if (!Unit().IsMatch(figure.Text ?? ""))
                errors.Add($"/figures/{i}/text: \"{figure.Text}\" must show its unit: ₽, %, руб. or another currency; if the page omits it, infer it from the context and set inferredUnit to true");
            if (!(figure.Text ?? "").Any(char.IsDigit) || FactCheck.MissingNumbers(figure.Text ?? "", sourceText).Count > 0)
                errors.Add($"/figures/{i}: the number of \"{figure.Text}\" is not on the page; list only figures the page shows");
            if (!haystack.Contains(Verbatim.Normalize(figure.Source ?? "")))
                errors.Add($"/figures/{i}/source: \"{figure.Source}\" is not on the page word for word; copy the phrase the figure comes from exactly");
        }

        return new(Merge(draft, snapshot) with { SourceText = sourceText }, errors);
    }

    static SiteFacts Merge(Draft draft, SiteSnapshot snapshot)
    {
        var markup = snapshot.Page.Product;
        var pageType = markup is not null ? "product" : draft.PageType;
        SiteProduct? product = null;
        if (markup is not null)
            product = new SiteProduct(
                markup.Source,
                markup.Name ?? draft.Product?.Name,
                markup.Price ?? draft.Product?.Price,
                markup.OldPrice ?? draft.Product?.OldPrice,
                markup.Currency ?? draft.Product?.Currency,
                markup.Availability,
                markup.Rating,
                markup.ReviewCount,
                draft.Product?.Features ?? []);
        else if (pageType == "product" && draft.Product is { } p)
            product = new SiteProduct("model", p.Name, p.Price, p.OldPrice, p.Currency, null, null, null, p.Features ?? []);

        return new SiteFacts(
            snapshot.FinalUrl,
            pageType,
            draft.BrandName,
            string.IsNullOrWhiteSpace(draft.Language) ? snapshot.Page.Language ?? "ru" : draft.Language,
            draft.ValueProposition,
            draft.Offers ?? [],
            draft.Benefits ?? [],
            draft.Audience ?? [],
            draft.Tone,
            draft.Prices ?? [],
            product,
            snapshot.Page.Ctas,
            draft.Contacts ?? [],
            draft.Palette ?? new SitePalette("#FFFFFF", "#111111", "#2F6FEB"),
            snapshot.Assets.FirstOrDefault(a => a.Role == "logo")?.Id,
            snapshot.Assets,
            snapshot.Directory,
            Segments: draft.Segments,
            Figures: draft.Figures?.Select(f => f with { Text = f.Shown }).ToList(),
            Socials: File.Exists(Path.Combine(snapshot.Directory, "page.html")) ? PageExtractor.Socials(File.ReadAllText(Path.Combine(snapshot.Directory, "page.html"))) : []);
    }

    [GeneratedRegex(@"(₽|%|руб|\$|€|£|¥|USD|EUR|RUB)", RegexOptions.IgnoreCase)]
    private static partial Regex Unit();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
