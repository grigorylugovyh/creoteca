using Creoteca.Generation.Stages;
using Xunit;

namespace Creoteca.Generation.Tests;

public class AdFormatsTests
{
    [Fact]
    public void EveryFormatOfTheLibraryHasA15And30SecondSkeleton()
    {
        var formats = AdFormats.Default;

        Assert.Equal(["before-after", "day-with", "demo", "price-reveal", "problem-solution", "testimonial", "three-reasons", "unboxing", "versus"], formats.Select(f => f.Id));
        foreach (var format in formats)
        {
            var shortSlots = format.SlotsFor(15);
            var longSlots = format.SlotsFor(30);
            Assert.Equal("hook", shortSlots[0].Role);
            Assert.Equal("offer", shortSlots[^1].Role);
            Assert.Equal(shortSlots, longSlots.Where(s => !s.Only30));
            Assert.True(longSlots.Count(s => s.Only30 && !s.Optional) >= AdFormats.MinLongSlots, format.Id);
        }
    }

    [Theory]
    [InlineData("""{ "role": "body", "what": "довод", "takes": ["magic"] }""", "kind \"magic\"")]
    [InlineData("""{ "role": "body", "what": "довод", "takes": ["result"], "only30": true, "optional": true }""", "only30")]
    [InlineData("""{ "role": "offer" }""", "one offer")]
    public void BrokenFormatFailsAtStart(string slot, string message)
    {
        var directory = Directory.CreateTempSubdirectory("creoteca-formats-").FullName;
        var slots = $$"""
            [{ "role": "hook" }, { "role": "body", "what": "довод", "takes": ["result"] },
             { "role": "body", "what": "a", "takes": ["result"], "only30": true }, { "role": "body", "what": "b", "takes": ["ease"], "only30": true },
             { "role": "body", "what": "c", "takes": ["trust"], "only30": true }, {{slot}}, { "role": "offer" }]
            """;
        if (message == "only30")
            slots = slots.Replace("""{ "role": "body", "what": "b", "takes": ["ease"], "only30": true },""", "");
        File.WriteAllText(Path.Combine(directory, "broken.json"), $$"""{ "name": "Сломанный", "what": "что", "when": "когда", "whenNot": "нет", "hookScene": "хук", "hero": "предмет", "photo": "фото", "slots": {{slots}} }""");

        var error = Assert.Throws<InvalidDataException>(() => AdFormats.Load(directory));

        Assert.Contains("broken.json", error.Message);
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void CatalogTellsTheModelWhenAFormatFitsAndItsSkeleton()
    {
        var catalog = AdFormats.Catalog(AdFormats.Default, ["before-after"]);

        Assert.Contains("### before-after", catalog);
        Assert.Contains("Когда нет:", catalog);
        Assert.Contains("Скелет 15 с: хук · ", catalog);
        Assert.Contains("Скелет 30 с: хук · ", catalog);
        Assert.DoesNotContain("### demo", catalog);
    }
}
