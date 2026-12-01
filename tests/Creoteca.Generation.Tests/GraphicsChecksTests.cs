using System.Text.Json;
using System.Text.Json.Nodes;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Stages;
using Xunit;

namespace Creoteca.Generation.Tests;

public class GraphicsChecksTests
{
    static SceneDirection Plan() => JsonSerializer.Deserialize<SceneDirection>(File.ReadAllText(Repo.Path("fixtures/scene-plans/leaf.json")), JsonReply.Options)!;

    static JsonNode Valid() => JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scene-plans/leaf-graphics.json")))!;

    static Dictionary<string, DrawnGraphic> Drawn(JsonNode graphics) =>
        JsonSerializer.Deserialize<Dictionary<string, DrawnGraphic>>(graphics.ToJsonString(), JsonReply.Options)!;

    static List<string> After(Action<JsonNode> change)
    {
        var graphics = Valid();
        change(graphics);
        var check = GraphicsChecks.Check(Plan(), Drawn(graphics));
        return [.. check.Errors, .. check.Notes];
    }

    static void Svg(JsonNode graphics, string name, Func<string, string> change) =>
        graphics[name]!["svg"] = change(graphics[name]!["svg"]!.GetValue<string>());

    [Fact]
    public void SampleGraphicsPass() => Assert.Empty(GraphicsChecks.Check(Plan(), Drawn(Valid())).Errors);

    [Fact]
    public void EveryGraphicOfThePlanIsDrawn() =>
        Assert.Contains(After(g => g.AsObject().Remove("check")), e => e.StartsWith("/graphics/check:"));

    [Fact]
    public void NoGraphicBeyondThePlan() =>
        Assert.Contains(After(g => g["sun"] = Valid()["check"]!.DeepClone()), e => e.StartsWith("/graphics/sun:"));

    [Fact]
    public void SvgHasNoText() =>
        Assert.Contains(After(g => Svg(g, "leaf", s => s.Replace("</svg>", "<text x='0' y='20'>Лист</text></svg>"))), e => e.StartsWith("/graphics/leaf/svg:") && e.Contains("text"));

    [Fact]
    public void SvgMustBeAnSvgDocument() =>
        Assert.Contains(After(g => g["leaf"]!["svg"] = "<div>leaf</div>"), e => e.StartsWith("/graphics/leaf/svg:"));

    [Fact]
    public void SvgNeedsAViewBox() =>
        Assert.Contains(After(g => Svg(g, "check", s => s.Replace("viewBox=\"0 0 100 100\" ", ""))), e => e.StartsWith("/graphics/check/svg:") && e.Contains("viewBox"));

    [Fact]
    public void ValuesNameExactlyTheStatesOfThePlan() =>
        Assert.Contains(After(g =>
        {
            var values = g["leaf"]!["values"]!.AsObject();
            values["yellow"] = values["tired"]!.DeepClone();
            values.Remove("tired");
        }), e => e.StartsWith("/graphics/leaf/values:") && e.Contains("tired"));

    [Fact]
    public void EveryStateSetsTheSamePartsAndProperties() =>
        Assert.Contains(After(g => g["leaf"]!["values"]!["green"]!.AsObject().Remove("vein")), e => e.StartsWith("/graphics/leaf/values/green:") && e.Contains("vein"));

    [Fact]
    public void PartsOfAStateAreInTheSvg() =>
        Assert.Contains(After(g =>
        {
            foreach (var state in new[] { "tired", "green" })
                g["leaf"]!["values"]![state]!["stem"] = new JsonObject { ["fill"] = "#00FF00" };
        }), e => e.StartsWith("/graphics/leaf/values/tired/stem:"));

    [Fact]
    public void OnlyKnownPropertiesChange() =>
        Assert.Contains(After(g =>
        {
            foreach (var state in new[] { "hidden", "shown" })
                g["check"]!["values"]![state]!["ring"]!["color"] = "#FFFFFF";
        }), e => e.StartsWith("/graphics/check/values/hidden/ring/color:"));

    [Fact]
    public void OpacityIsBetweenZeroAndOne() =>
        Assert.Contains(After(g => g["check"]!["values"]!["shown"]!["tick"]!["opacity"] = 2), e => e.StartsWith("/graphics/check/values/shown/tick/opacity:"));

    [Fact]
    public void MorphIsOnlyForPaths() =>
        Assert.Contains(After(g =>
        {
            g["check"]!["values"]!["hidden"]!["ring"]!["morph"] = "M0 0 L10 10";
            g["check"]!["values"]!["shown"]!["ring"]!["morph"] = "M0 0 L20 20";
        }), e => e.StartsWith("/graphics/check/values/hidden/ring/morph:") && e.Contains("path"));

    [Fact]
    public void CodeTouchesOnlyItsSvg() =>
        Assert.Contains(After(g => g["leaf"]!["code"] = "document.body.style.background = 'red';"), e => e.StartsWith("/graphics/leaf/code:"));

    [Fact]
    public void AppliedGraphicsAreSanitized()
    {
        var graphics = Valid();
        Svg(graphics, "leaf", s => s.Replace("<path data-part=\"blade\"", "<path onclick=\"alert(1)\" data-part=\"blade\""));

        var check = GraphicsChecks.Check(Plan(), Drawn(graphics));
        var plan = GraphicsChecks.Apply(Plan(), check.Graphics);

        Assert.Empty(check.Errors);
        Assert.DoesNotContain("onclick", plan.Graphics["leaf"].Svg);
        Assert.Contains("data-part=\"blade\"", plan.Graphics["leaf"].Svg);
        Assert.Equal("#5E9E5A", plan.Graphics["leaf"].Values!.Value.GetProperty("green").GetProperty("blade").GetProperty("fill").GetString());
        Assert.Contains(check.Notes, n => n.Contains("onclick"));
    }

    [Fact]
    public void EveryCheckHasARule()
    {
        var source = File.ReadAllText(Repo.Path("src/Creoteca.Generation/Stages/GraphicsChecks.cs"));
        var codes = System.Text.RegularExpressions.Regex.Matches(source, @"Fail\(""([a-z.]+)""").Select(m => m.Groups[1].Value).ToHashSet();

        Assert.True(codes.Count >= 7, string.Join(", ", codes));
        foreach (var code in codes)
            Assert.Single(GraphicsChecks.Rules, r => r.Code == code);
    }
}
