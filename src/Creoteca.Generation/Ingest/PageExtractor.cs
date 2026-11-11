using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Creoteca.Generation.Ingest;

public sealed record ImageCandidate(string Url, int? Width, string? Alt, string Role);

public sealed record ProductMarkup(
    string Source,
    string? Name,
    string? Description,
    decimal? Price,
    decimal? OldPrice,
    string? Currency,
    string? Availability,
    double? Rating,
    int? ReviewCount,
    IReadOnlyList<string> Images,
    IReadOnlyList<string> Videos);

public sealed record PageFacts(
    string Url,
    string? Title,
    string? Description,
    string? Language,
    string? ThemeColor,
    string PageType,
    IReadOnlyList<string> Headings,
    IReadOnlyList<string> Ctas,
    string Text,
    ProductMarkup? Product,
    IReadOnlyList<ImageCandidate> Images,
    IReadOnlyList<string> Icons,
    IReadOnlyList<string> Videos);

public static partial class PageExtractor
{
    const int MaxTextLength = 15_000;
    const int MaxCtaLength = 40;

    public static PageFacts Extract(string html, Uri baseUrl)
    {
        var doc = new HtmlParser().ParseDocument(html);
        string? Absolute(string? url) =>
            string.IsNullOrWhiteSpace(url) || url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(baseUrl, url.Trim(), out var u)
                ? null
                : u.ToString();

        var product = JsonLdProduct(doc, Absolute) ?? MicrodataProduct(doc, Absolute) ?? OpenGraphProduct(doc, Absolute);
        if (product is not null && product.OldPrice is null && OldPrice(doc) is { } oldPrice)
            product = product with { OldPrice = oldPrice };

        var images = new List<ImageCandidate>();
        void AddImage(string? url, int? width, string? alt, string role)
        {
            if (url is null)
                return;
            var index = images.FindIndex(i => i.Url == url);
            if (index < 0)
                images.Add(new(url, width, alt, role));
            else if (role != "content")
                images[index] = images[index] with { Role = role };
        }

        foreach (var img in doc.QuerySelectorAll("img"))
        {
            var url = Absolute(LargestFromSrcset(img.GetAttribute("srcset")) ?? img.GetAttribute("data-src") ?? img.GetAttribute("src"));
            var width = int.TryParse(img.GetAttribute("width"), out var w) ? w : (int?)null;
            AddImage(url, width, img.GetAttribute("alt"), IsLogo(img) ? "logo" : "content");
        }
        AddImage(Absolute(Meta(doc, "og:image")), null, null, "content");
        foreach (var url in product?.Images ?? [])
            AddImage(url, null, product!.Name, "product");

        var videos = doc.QuerySelectorAll("video[src], video source[src]")
            .Select(v => Absolute(v.GetAttribute("src")))
            .Concat(product?.Videos ?? [])
            .OfType<string>()
            .Distinct()
            .ToList();

        var icons = doc.QuerySelectorAll("link[rel~='apple-touch-icon']")
            .Concat(doc.QuerySelectorAll("link[rel~='icon']"))
            .Select(l => Absolute(l.GetAttribute("href")))
            .OfType<string>()
            .Distinct()
            .ToList();

        return new PageFacts(
            baseUrl.ToString(),
            Clean(doc.Title),
            Meta(doc, "description") ?? Meta(doc, "og:description"),
            doc.DocumentElement.GetAttribute("lang"),
            Meta(doc, "theme-color"),
            product is null ? "unknown" : "product",
            doc.QuerySelectorAll("h1, h2, h3").Select(h => Clean(h.TextContent)).OfType<string>().ToList(),
            Ctas(doc),
            BodyText(doc),
            product,
            images,
            icons,
            videos);
    }

    public static List<string> Socials(string html) =>
        [.. new HtmlParser().ParseDocument(html).QuerySelectorAll("a[href]")
            .Select(a => Uri.TryCreate(a.GetAttribute("href"), UriKind.Absolute, out var url) ? url : null)
            .OfType<Uri>()
            .Where(url => SocialHosts.Contains(url.Host.StartsWith("www.") ? url.Host[4..] : url.Host) && url.AbsolutePath.Trim('/').Length > 0 && !url.AbsolutePath.Contains("share", StringComparison.OrdinalIgnoreCase))
            .Select(url => $"{(url.Host.StartsWith("www.") ? url.Host[4..] : url.Host)}/{url.AbsolutePath.Trim('/')}")
            .Distinct()];

    static readonly HashSet<string> SocialHosts = ["vk.com", "t.me", "wa.me", "ok.ru", "youtube.com", "rutube.ru", "dzen.ru", "instagram.com", "tiktok.com", "max.ru"];

    public static IReadOnlyList<string> LinkedImageAlts(string html, Uri pageUrl) =>
        new HtmlParser().ParseDocument(html).QuerySelectorAll("a[href] img[alt]")
            .Where(img => img.Closest("a[href]") is { } a
                && Uri.TryCreate(pageUrl, a.GetAttribute("href")!.Trim(), out var target)
                && target.Host == pageUrl.Host
                && target.AbsolutePath.TrimEnd('/') != pageUrl.AbsolutePath.TrimEnd('/')
                && !ImageFile().IsMatch(target.AbsolutePath))
            .Select(img => img.GetAttribute("alt")!.Trim())
            .Where(alt => alt.Length > 0)
            .Distinct()
            .ToList();

    public static decimal? ParsePrice(string? text)
    {
        if (text is null)
            return null;
        var raw = PriceChars().Replace(text, "").Trim('.', ',');
        if (raw.Length == 0)
            return null;

        var lastComma = raw.LastIndexOf(',');
        var lastDot = raw.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
        {
            var decimalSeparator = lastComma > lastDot ? ',' : '.';
            raw = raw.Replace(decimalSeparator == ',' ? "." : ",", "").Replace(',', '.');
        }
        else if (lastComma >= 0)
            raw = raw.Length - lastComma - 1 is 1 or 2 ? raw.Replace(',', '.') : raw.Replace(",", "");
        else if (raw.Count(c => c == '.') > 1)
            raw = raw.Replace(".", "");

        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    static string? Meta(IDocument doc, string name) =>
        Clean((doc.QuerySelector($"meta[name='{name}']") ?? doc.QuerySelector($"meta[property='{name}']"))?.GetAttribute("content"));

    static string? Clean(string? text)
    {
        if (text is null)
            return null;
        var clean = Whitespace().Replace(text, " ").Trim();
        return clean.Length == 0 ? null : clean;
    }

    static string BodyText(IDocument doc)
    {
        var body = doc.Body?.Clone() as IElement;
        if (body is null)
            return "";
        foreach (var node in body.QuerySelectorAll("script, style, noscript, template, svg").ToList())
            node.Remove();
        var text = Clean(body.TextContent) ?? "";
        return text.Length > MaxTextLength ? text[..MaxTextLength] : text;
    }

    static List<string> Ctas(IDocument doc) =>
        doc.QuerySelectorAll("button, a[class*='btn'], a[class*='button'], input[type='submit']")
            .Select(e => Clean(e.TagName == "INPUT" ? e.GetAttribute("value") : e.TextContent))
            .OfType<string>()
            .Where(t => t.Length <= MaxCtaLength)
            .Distinct()
            .Take(20)
            .ToList();

    static bool IsLogo(IElement img)
    {
        var hints = string.Join(' ', img.ClassName, img.Id, img.GetAttribute("alt"), img.GetAttribute("src")).ToLowerInvariant();
        return hints.Contains("logo") || hints.Contains("логотип");
    }

    static string? LargestFromSrcset(string? srcset)
    {
        if (string.IsNullOrWhiteSpace(srcset))
            return null;
        return srcset.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length > 0)
            .Select(parts => (Url: parts[0], Size: parts.Length > 1 && double.TryParse(parts[1].TrimEnd('w', 'x'), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 1))
            .MaxBy(c => c.Size).Url;
    }

    static decimal? OldPrice(IDocument doc) =>
        doc.QuerySelectorAll("[class*='old'], [class*='Old'], [class*='crossed'], del, s")
            .Where(e => e.ClassName is null || OldPriceClass().IsMatch(e.ClassName) || e.TagName is "DEL" or "S")
            .Select(e => ParsePrice(e.TextContent))
            .FirstOrDefault(p => p is > 0);

    static ProductMarkup? JsonLdProduct(IDocument doc, Func<string?, string?> absolute)
    {
        foreach (var script in doc.QuerySelectorAll("script[type='application/ld+json']"))
        {
            JsonDocument json;
            try
            {
                json = JsonDocument.Parse(script.TextContent);
            }
            catch (JsonException)
            {
                continue;
            }
            using (json)
            {
                if (FindProduct(json.RootElement) is { } p)
                    return ReadJsonLdProduct(p, absolute);
            }
        }
        return null;
    }

    static JsonElement? FindProduct(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (FindProduct(item) is { } found)
                    return found;
            return null;
        }
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        if (element.TryGetProperty("@type", out var type) && Types(type).Contains("Product"))
            return element;
        return element.TryGetProperty("@graph", out var graph) ? FindProduct(graph) : null;
    }

    static IEnumerable<string> Types(JsonElement type) =>
        type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString() ?? "") : [type.GetString() ?? ""];

    static ProductMarkup ReadJsonLdProduct(JsonElement p, Func<string?, string?> absolute)
    {
        var offer = p.TryGetProperty("offers", out var offers)
            ? offers.ValueKind == JsonValueKind.Array && offers.GetArrayLength() > 0 ? offers[0] : offers
            : default;
        var rating = p.TryGetProperty("aggregateRating", out var r) ? r : default;

        var images = Values(p, "image")
            .Select(i => i.ValueKind == JsonValueKind.Object ? Str(i, "url") ?? Str(i, "contentUrl") : i.GetString())
            .Select(absolute).OfType<string>().Distinct().ToList();
        var videos = Values(p, "video").Concat(Values(p, "subjectOf"))
            .Where(v => v.ValueKind == JsonValueKind.Object && v.TryGetProperty("@type", out var t) && Types(t).Contains("VideoObject"))
            .Select(v => absolute(Str(v, "contentUrl") ?? Str(v, "embedUrl")))
            .OfType<string>().Distinct().ToList();

        return new ProductMarkup(
            "json-ld",
            Str(p, "name"),
            Str(p, "description"),
            ParsePrice(Str(offer, "price") ?? Str(offer, "lowPrice")),
            null,
            Str(offer, "priceCurrency"),
            Str(offer, "availability")?.Split('/').Last(),
            double.TryParse(Str(rating, "ratingValue"), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null,
            int.TryParse(Str(rating, "reviewCount") ?? Str(rating, "ratingCount"), out var count) ? count : null,
            images,
            videos);
    }

    static IEnumerable<JsonElement> Values(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
            return [];
        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToList() : [value];
    }

    static string? Str(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    static ProductMarkup? MicrodataProduct(IDocument doc, Func<string?, string?> absolute)
    {
        var scope = doc.QuerySelector("[itemscope][itemtype*='schema.org/Product']");
        if (scope is null)
            return null;

        string? Prop(string name)
        {
            var e = scope.QuerySelector($"[itemprop='{name}']");
            return e is null ? null : Clean(e.GetAttribute("content") ?? e.GetAttribute("href") ?? e.GetAttribute("src") ?? e.TextContent);
        }

        return new ProductMarkup(
            "microdata",
            Prop("name"),
            Prop("description"),
            ParsePrice(Prop("price") ?? Prop("lowPrice")),
            null,
            Prop("priceCurrency"),
            Prop("availability")?.Split('/').Last(),
            double.TryParse(Prop("ratingValue"), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null,
            int.TryParse(Prop("reviewCount") ?? Prop("ratingCount"), out var count) ? count : null,
            scope.QuerySelectorAll("[itemprop='image']").Select(e => absolute(e.GetAttribute("src") ?? e.GetAttribute("content") ?? e.GetAttribute("href"))).OfType<string>().Distinct().ToList(),
            []);
    }

    static ProductMarkup? OpenGraphProduct(IDocument doc, Func<string?, string?> absolute)
    {
        if (Meta(doc, "og:type") is not ("product" or "product.item"))
            return null;
        return new ProductMarkup(
            "open-graph",
            Meta(doc, "og:title"),
            Meta(doc, "og:description"),
            ParsePrice(Meta(doc, "product:price:amount")),
            null,
            Meta(doc, "product:price:currency"),
            Meta(doc, "product:availability"),
            null,
            null,
            absolute(Meta(doc, "og:image")) is { } image ? [image] : [],
            []);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[^\d.,]")]
    private static partial Regex PriceChars();

    [GeneratedRegex(@"(old|was|crossed|line-through)", RegexOptions.IgnoreCase)]
    private static partial Regex OldPriceClass();

    [GeneratedRegex(@"\.(jpe?g|png|webp|gif|avif|svg)$", RegexOptions.IgnoreCase)]
    private static partial Regex ImageFile();
}
