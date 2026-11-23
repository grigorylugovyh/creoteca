using System.Xml.Linq;
using Creoteca.Render.Security;

namespace Creoteca.Render.Tests;

public class SvgSanitizerTests
{
    const string Ns = "xmlns=\"http://www.w3.org/2000/svg\"";

    static XElement Clean(string svg) => XElement.Parse(SvgSanitizer.Sanitize(svg).Svg);

    static IEnumerable<string> Names(XElement root) => root.DescendantsAndSelf().Select(e => e.Name.LocalName);

    [Fact]
    public void KeepsDrawingElementsAndAttributes()
    {
        var svg = $"""
            <svg {Ns} viewBox="0 0 100 100">
              <defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#000"/></linearGradient></defs>
              <g transform="translate(10 10)" opacity="0.8">
                <path d="M0 0 L10 10 Z" fill="url(#g)" stroke="#123456" stroke-width="2"/>
                <circle cx="50" cy="50" r="10" fill="#f00"/>
                <rect x="1" y="2" width="3" height="4" rx="1"/>
                <polygon points="0,0 10,0 5,5"/>
              </g>
            </svg>
            """;

        var result = SvgSanitizer.Sanitize(svg);

        Assert.Empty(result.Removed);
        var root = XElement.Parse(result.Svg);
        Assert.Equal(["svg", "defs", "linearGradient", "stop", "stop", "g", "path", "circle", "rect", "polygon"], Names(root));
        Assert.Equal("url(#g)", root.Descendants().Single(e => e.Name.LocalName == "path").Attribute("fill")!.Value);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>", "script")]
    [InlineData("<foreignObject><div xmlns=\"http://www.w3.org/1999/xhtml\">x</div></foreignObject>", "foreignObject")]
    [InlineData("<style>circle{fill:url(http://evil/)}</style>", "style")]
    [InlineData("<image href=\"https://evil/x.png\" width=\"10\" height=\"10\"/>", "image")]
    [InlineData("<a href=\"javascript:alert(1)\"><circle r=\"1\"/></a>", "a")]
    [InlineData("<animate attributeName=\"href\" to=\"javascript:alert(1)\"/>", "animate")]
    [InlineData("<set attributeName=\"onload\" to=\"alert(1)\"/>", "set")]
    [InlineData("<text x=\"0\" y=\"10\">hello</text>", "text")]
    public void RemovesUnsafeElementsWithContent(string inner, string removed)
    {
        var root = Clean($"<svg {Ns}><circle r=\"5\"/>{inner}</svg>");

        Assert.DoesNotContain(removed, Names(root));
        Assert.Contains("circle", Names(root));
        Assert.DoesNotContain("alert", root.ToString());
    }

    [Theory]
    [InlineData("onload=\"alert(1)\"")]
    [InlineData("onclick=\"alert(1)\"")]
    [InlineData("style=\"fill:url(https://evil/)\"")]
    [InlineData("fill=\"url(https://evil/#a)\"")]
    [InlineData("class=\"x\"")]
    [InlineData("data-x=\"1\"")]
    public void RemovesUnsafeAttributes(string attribute)
    {
        var root = Clean($"<svg {Ns}><circle r=\"5\" {attribute}/></svg>");

        var circle = root.Elements().Single();
        Assert.Equal(["r"], circle.Attributes().Select(a => a.Name.LocalName));
    }

    [Fact]
    public void KeepsPartNamesAndDropsOddOnes()
    {
        var root = Clean($"<svg {Ns}><path data-part=\"blade-1\" d=\"M0 0\"/><path data-part=\"url(#x)\" d=\"M0 0\"/><circle data-part=\"a b\" r=\"1\"/></svg>");

        var parts = root.Elements().Select(e => e.Attribute("data-part")?.Value).ToList();
        Assert.Equal(["blade-1", null, null], parts);
    }

    [Fact]
    public void KeepsOnlyInternalUseReferences()
    {
        var root = Clean($"""
            <svg {Ns} xmlns:xlink="http://www.w3.org/1999/xlink">
              <defs><circle id="dot" r="2"/></defs>
              <use xlink:href="#dot" x="5"/>
              <use href="https://evil/sprite.svg#dot"/>
              <use href="data:image/svg+xml;base64,AAAA"/>
            </svg>
            """);

        var uses = root.Elements().Where(e => e.Name.LocalName == "use").ToList();
        var use = Assert.Single(uses);
        Assert.Equal("#dot", use.Attribute("href")!.Value);
        Assert.DoesNotContain("xlink", root.ToString());
    }

    [Fact]
    public void RejectsDoctypeAndEntities()
    {
        var svg = $"""
            <?xml version="1.0"?>
            <!DOCTYPE svg [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">]>
            <svg {Ns}><title>&b;</title></svg>
            """;

        Assert.Throws<SvgRejectedException>(() => SvgSanitizer.Sanitize(svg));
    }

    [Fact]
    public void RejectsTooManyNodes()
    {
        var svg = $"<svg {Ns}>{string.Concat(Enumerable.Repeat("<circle r=\"1\"/>", SvgSanitizer.MaxNodes + 1))}</svg>";

        Assert.Throws<SvgRejectedException>(() => SvgSanitizer.Sanitize(svg));
    }

    [Fact]
    public void RejectsTooLargeInput()
    {
        var svg = $"<svg {Ns}><path d=\"M0 0 {new string('L', SvgSanitizer.MaxBytes)}\"/></svg>";

        Assert.Throws<SvgRejectedException>(() => SvgSanitizer.Sanitize(svg));
    }

    [Theory]
    [InlineData("<html><body/></html>")]
    [InlineData("<svg><circle r=\"1\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><circle r=\"1\">")]
    [InlineData("not xml")]
    public void RejectsNonSvgOrMalformedInput(string svg)
    {
        Assert.Throws<SvgRejectedException>(() => SvgSanitizer.Sanitize(svg));
    }

    [Fact]
    public void ReportsRemovedNodes()
    {
        var result = SvgSanitizer.Sanitize($"<svg {Ns}><script/><circle r=\"1\" onload=\"x\"/></svg>");

        Assert.Contains("element script", result.Removed);
        Assert.Contains("attribute onload on circle", result.Removed);
    }
}
