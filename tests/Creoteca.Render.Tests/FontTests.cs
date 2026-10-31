using System.Text.Json.Nodes;
using Creoteca.Render.Capture;

namespace Creoteca.Render.Tests;

public class FontTests
{
    const string MissingGlyphs = """
        pair => {
          const { fontPairs, headingWeights, bodyWeights } = window.__creoteca;
          const p = fontPairs[pair];
          const ctx = document.createElement('canvas').getContext('2d');
          const missing = [];
          for (const [stack, weights] of [[`"${p.heading}", "${p.body}"`, headingWeights], [`"${p.body}"`, bodyWeights]])
            for (const weight of weights)
              for (const ch of ['R', 'g', 'Ж', 'ё', '₽', '0']) {
                const width = fallback => { ctx.font = `${weight} 80px ${stack}, ${fallback}`; return ctx.measureText(ch).width; };
                if (width('monospace') !== width('serif')) missing.push(`${stack} ${weight} ${ch}`);
              }
          return missing;
        }
        """;

    public static TheoryData<string> Pairs => ["modern", "bold", "premium", "elegant", "promo", "soft"];

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task PairDrawsLatinCyrillicAndRubleWithItsOwnFonts(string pair)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")))!;
        doc["brand"]!["fonts"] = pair;
        await using var session = await PlayerSession.OpenAsync(doc.ToJsonString(), Repo.Path("fixtures/scenes"), TestTargets.Get("vk", "1x1", 15));

        var missing = await session.EvaluateAsync<string[]>(MissingGlyphs, pair);

        Assert.Empty(missing);
    }
}
