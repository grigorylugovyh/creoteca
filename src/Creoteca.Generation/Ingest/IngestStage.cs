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
        SitePalette Palette);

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
            snapshot.Directory);
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
