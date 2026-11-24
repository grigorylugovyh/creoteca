using System.Text.Json;
using Creoteca.Render.Dictionaries;
using Xunit;

namespace Creoteca.Render.Tests;

public class VocabularyTests
{
    static readonly Vocabularies All = Vocabularies.Default;

    [Fact]
    public void EveryDictionaryLoads()
    {
        Assert.Equal(32, All.Devices.Ids.Count());
        Assert.Equal(13, All.Transitions.Ids.Count());
        Assert.Equal(["colorSweep", "kenBurns", "parallax", "sway"], All.Effects.Ids.Order());
        Assert.Contains("slideUp", All.Enter.Ids);
        Assert.Contains("numberCountUp", All.Enter.Ids);
        Assert.Equal(["bold", "elegant", "modern", "premium", "promo", "soft"], All.FontPairs.Ids.Order());
        Assert.Equal(11, All.Fonts.Count);
        Assert.Equal(["background", "camera", "finale", "layout", "opening", "peak", "structure", "tempo", "twist"], All.Axes.Keys.Order());
        Assert.Equal(["one-scene", "scenes"], All.Axes["structure"].Ids.Order());
        Assert.All(All.Axes.Values, axis => Assert.True(axis.Entries.Count >= 2, axis.Name));
        Assert.All(All.Axes.Values.SelectMany(a => a.Entries), v => Assert.False(string.IsNullOrWhiteSpace(v.What), v.Id));
        Assert.Equal(All.Axes.Keys.Order(), All.AxisNames.Ids.Order());
    }

    [Fact]
    public void AxisWithoutADescriptionFailsTheLoad()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(Path.Combine(root, "tempo"));
        File.WriteAllText(Path.Combine(root, "tempo", "even.json"), """{ "what": "ровно" }""");
        File.WriteAllText(Path.Combine(root, "tempo", "rising.json"), """{ "what": "нарастает" }""");

        var error = Assert.Throws<InvalidDataException>(() => Vocabularies.LoadAxes(root));

        Assert.Contains("tempo.json", error.Message);
    }

    [Fact]
    public void ConflictWithAnUnknownVariantFailsTheLoad()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(Path.Combine(root, "tempo"));
        File.WriteAllText(Path.Combine(root, "tempo.json"), """{ "name": "темп", "what": "ритм ролика" }""");
        File.WriteAllText(Path.Combine(root, "tempo", "even.json"), """{ "what": "ровно", "conflicts": ["layout/center"] }""");
        File.WriteAllText(Path.Combine(root, "tempo", "rising.json"), """{ "what": "нарастает" }""");

        var error = Assert.Throws<InvalidDataException>(() => Vocabularies.LoadAxes(root));

        Assert.Contains("even.json", error.Message);
        Assert.Contains("layout/center", error.Message);
    }

    [Fact]
    public void EmptyHalfConflictsWithACenteredLayout() =>
        Assert.Contains("layout/center", All.Axes["twist"].Find("empty-half")!.Conflicts!);

    [Fact]
    public void AxisWithOneVariantFailsTheLoad()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(Path.Combine(root, "tempo"));
        File.WriteAllText(Path.Combine(root, "tempo.json"), """{ "name": "темп", "what": "ритм ролика" }""");
        File.WriteAllText(Path.Combine(root, "tempo", "even.json"), """{ "what": "ровно" }""");

        var error = Assert.Throws<InvalidDataException>(() => Vocabularies.LoadAxes(root));

        Assert.Contains("tempo", error.Message);
        Assert.Contains("2", error.Message);
    }

    [Fact]
    public void EveryRuntimePresetHasAnImplementation()
    {
        Assert.All(All.Enter.Entries.Concat(All.Effects.Entries), e => Assert.False(string.IsNullOrWhiteSpace(e.Script), e.Id));
        Assert.All(All.Enter.Entries.Concat(All.Effects.Entries), e => Assert.True(e.Duration > 0, e.Id));
    }

    [Fact]
    public void FontPairsUseKnownFonts() =>
        Assert.All(All.FontPairs.Entries, p => Assert.Contains(p.Heading, All.Fonts.Select(f => f.Family)));

    [Theory]
    [InlineData("""{ "params": { "distance": { "type": "number", "default": 5, "min": 0, "max": 1 } } }""", "default")]
    [InlineData("""{ "params": { "distance": { "type": "speed", "default": 1 } } }""", "type")]
    [InlineData("""{ "params": { "mode": { "type": "option", "default": "x", "options": ["in", "out"] } } }""", "default")]
    [InlineData("""{ "what": """, "broken.json")]
    public void BrokenDescriptionFailsTheLoad(string json, string expected)
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(directory, "broken.json"), json);

        var error = Assert.Throws<InvalidDataException>(() => Vocabulary.Load(directory));

        Assert.Contains("broken.json", error.Message);
        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("slideUp", """{ "distance": 0.1, "fade": false }""", null)]
    [InlineData("slideUp", """{ "distance": 5 }""", "/elements/3/enter/params/distance")]
    [InlineData("slideUp", """{ "speed": 1 }""", "/elements/3/enter/params/speed")]
    [InlineData("slideUp", """{ "fade": "yes" }""", "/elements/3/enter/params/fade")]
    [InlineData("typewriter", """{ "cursorStyle": "star" }""", "/elements/3/enter/params/cursorStyle")]
    [InlineData("warp", "{}", "/elements/3/enter/preset")]
    public void ParametersAreCheckedAgainstTheDescription(string preset, string parameters, string? path)
    {
        var errors = All.Enter.Validate(preset, JsonDocument.Parse(parameters).RootElement, "/elements/3/enter");

        if (path is null)
            Assert.Empty(errors);
        else
            Assert.StartsWith(path + ":", Assert.Single(errors));
    }

    [Fact]
    public void ColorParametersAreHex()
    {
        Assert.Empty(All.Effects.Validate("colorSweep", JsonDocument.Parse("""{ "to": "#1A2B3C" }""").RootElement, "/e"));
        Assert.Single(All.Effects.Validate("colorSweep", JsonDocument.Parse("""{ "to": "red" }""").RootElement, "/e"));
    }

    [Fact]
    public void CatalogShowsTheDescriptionParametersAndExample()
    {
        var device = All.Devices.Catalog(["line-reveal"]);
        Assert.StartsWith("### line-reveal\nЧто: ", device);
        Assert.Contains("\n```js\n", device);
        Assert.DoesNotContain("### word-highlight", device);

        var enter = All.Enter.Catalog(["slideUp"]);
        Assert.StartsWith("### slideUp\n", enter);
        Assert.Contains("distance", enter);
        Assert.Contains("0.1", enter);
    }

    [Fact]
    public void FontFacesCoverEveryWeightAndSubset()
    {
        var css = FontFaces.Css(All.Fonts);

        Assert.Equal(All.Fonts.Sum(f => f.Weights.Count) * 3, css.Split('\n').Length);
        Assert.Contains("""@font-face { font-family: "Golos Text"; font-weight: 600; font-display: block; src: url("fonts/golos-text/golos-text-cyrillic-600-normal.woff2") format("woff2");""", css);
    }
}
