using System.Text.Json;
using System.Text.Json.Serialization;
using Creoteca.Generation.Llm;

namespace Creoteca.Generation.Ingest;

public sealed record SiteAsset(string Id, string Kind, string Role, string File, string? Alt, int? Width, int? Height, double? Duration, string? Description = null, string? Risk = null, string? Backdrop = null);

public sealed record RejectedAsset(string Id, string File, string Reason);

public sealed record PageColors(string? Background, string? Text, string? Header, IReadOnlyList<string> Candidates);

public sealed record SiteSnapshot(string Url, string FinalUrl, DateTimeOffset FetchedAt, PageFacts Page, PageColors Colors, List<SiteAsset> Assets)
{
    static readonly JsonSerializerOptions Json = new(JsonReply.Options)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [JsonIgnore]
    public string Directory { get; init; } = "";

    public List<string> Warnings { get; init; } = [];

    public List<RejectedAsset> Rejected { get; init; } = [];

    public void Save()
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(Path.Combine(Directory, "snapshot.json"), JsonSerializer.Serialize(this, Json));
    }

    public static SiteSnapshot Load(string directory) =>
        JsonSerializer.Deserialize<SiteSnapshot>(File.ReadAllText(Path.Combine(directory, "snapshot.json")), Json)! with { Directory = Path.GetFullPath(directory) };
}

public sealed partial record SiteFigure(string Text, string Kind, string? Caption, string Source, bool InferredUnit)
{
    public string Shown => Rouble().Replace(Text, " ₽").Trim();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s*\b(руб(лей|ля|ль)?\.?|р\.)(?=$|[\s,;)])", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Rouble();
}

public sealed record SitePrice(string Label, decimal Value, string? Currency, decimal? OldValue);

public sealed record SiteProduct(string Source, string? Name, decimal? Price, decimal? OldPrice, string? Currency, string? Availability, double? Rating, int? ReviewCount, IReadOnlyList<string> Features);

public sealed record SitePalette(string Background, string Text, string Accent);

public sealed record SiteFacts(
    string Url,
    string PageType,
    string BrandName,
    string Language,
    string? ValueProposition,
    IReadOnlyList<string> Offers,
    IReadOnlyList<string> Benefits,
    IReadOnlyList<string> Audience,
    string? Tone,
    IReadOnlyList<SitePrice> Prices,
    SiteProduct? Product,
    IReadOnlyList<string> Ctas,
    IReadOnlyList<string> Contacts,
    SitePalette Colors,
    string? LogoAssetId,
    IReadOnlyList<SiteAsset> Assets,
    string SnapshotDirectory,
    string SourceText = "",
    IReadOnlyList<AudienceSegment>? Segments = null,
    IReadOnlyList<SiteFigure>? Figures = null,
    IReadOnlyList<string>? Socials = null);

public sealed record AudienceSegment(string Id, string Who, string Situation, string Proof, int Level, decimal? EntryPrice = null, bool Primary = false);
