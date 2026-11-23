using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Creoteca.Render.Security;

public sealed record SvgSanitizeResult(string Svg, IReadOnlyList<string> Removed);

public sealed class SvgRejectedException(string message) : Exception(message);

public static partial class SvgSanitizer
{
    public const int MaxBytes = 200_000;
    public const int MaxNodes = 2_000;

    static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    static readonly HashSet<string> Elements =
    [
        "svg", "g", "defs", "path", "rect", "circle", "ellipse", "line", "polyline", "polygon",
        "linearGradient", "radialGradient", "stop", "clipPath", "mask", "use",
    ];

    static readonly HashSet<string> Attributes =
    [
        "id", "viewBox", "preserveAspectRatio", "width", "height", "x", "y", "x1", "y1", "x2", "y2",
        "cx", "cy", "r", "rx", "ry", "fx", "fy", "d", "points", "transform", "opacity",
        "fill", "fill-opacity", "fill-rule", "stroke", "stroke-width", "stroke-opacity", "stroke-linecap",
        "stroke-linejoin", "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset",
        "offset", "stop-color", "stop-opacity", "gradientUnits", "gradientTransform", "spreadMethod",
        "clip-path", "clip-rule", "clipPathUnits", "mask", "maskUnits", "maskContentUnits",
    ];

    public static SvgSanitizeResult Sanitize(string svg)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(svg) > MaxBytes)
            throw new SvgRejectedException($"SVG is larger than {MaxBytes} bytes");

        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new SvgRejectedException($"SVG is not valid XML: {e.Message}");
        }

        var root = document.Root!;
        if (root.Name != Svg + "svg")
            throw new SvgRejectedException("Root element must be svg in the SVG namespace");
        if (root.DescendantsAndSelf().Count() > MaxNodes)
            throw new SvgRejectedException($"SVG has more than {MaxNodes} elements");

        var removed = new List<string>();
        var clean = Clean(root, removed)!;
        return new(clean.ToString(SaveOptions.DisableFormatting), removed);
    }

    static XElement? Clean(XElement source, List<string> removed)
    {
        var name = source.Name.LocalName;
        if (source.Name.Namespace != Svg || !Elements.Contains(name))
        {
            removed.Add($"element {name}");
            return null;
        }

        var result = new XElement(Svg + name);
        foreach (var attribute in source.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            var attributeName = attribute.Name.LocalName;
            if (attributeName == "href" && name == "use" && (attribute.Name.Namespace == XNamespace.None || attribute.Name.Namespace == XLink) && InternalReference().IsMatch(attribute.Value))
                result.SetAttributeValue("href", attribute.Value);
            else if (attributeName == "data-part" && attribute.Name.Namespace == XNamespace.None && PartName().IsMatch(attribute.Value))
                result.SetAttributeValue(attributeName, attribute.Value);
            else if (attribute.Name.Namespace == XNamespace.None && Attributes.Contains(attributeName) && IsSafeValue(attribute.Value))
                result.SetAttributeValue(attributeName, attribute.Value);
            else
                removed.Add($"attribute {attributeName} on {name}");
        }

        if (name == "use" && result.Attribute("href") is null)
        {
            removed.Add("element use");
            return null;
        }

        foreach (var child in source.Elements())
            if (Clean(child, removed) is { } cleanChild)
                result.Add(cleanChild);
        return result;
    }

    static bool IsSafeValue(string value)
    {
        if (value.Contains(':') || value.Contains("expression", StringComparison.OrdinalIgnoreCase))
            return false;
        return !value.Contains("url(", StringComparison.OrdinalIgnoreCase) || InternalUrl().IsMatch(value.Trim());
    }

    [GeneratedRegex(@"^#[A-Za-z0-9_\-]+$")]
    private static partial Regex InternalReference();

    [GeneratedRegex(@"^url\(#[A-Za-z0-9_\-]+\)$")]
    private static partial Regex InternalUrl();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_\-]*$")]
    private static partial Regex PartName();
}
