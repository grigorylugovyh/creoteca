using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Render.Tests;

public class TextLayoutTests
{
    [Fact]
    public async Task MeasuresLinesAndHeightWithTheVideoFonts()
    {
        var empty = new Composition("1x1", 15, "", "", "Creative.timeline(() => {});");
        await using var session = await PlayerSession.OpenCompositionAsync(empty, Repo.Path("fixtures/scenes"), TestTargets.Get("yandex-direct", "1x1", 15));
        const string text = "Ведём дело в суде · выплата компенсации вам";

        var layouts = await session.TextLayoutAsync([
            new(text, "Manrope", 700, 60, 2000, 1.15),
            new(text, "Manrope", 700, 60, 500, 1.15),
            new("Компенсация", "Unbounded", 700, 120, 300, 1.1),
        ]);

        Assert.Equal(1, layouts[0].Lines);
        Assert.InRange(layouts[0].Height, 60 * 1.15 - 1, 60 * 1.15 + 1);
        Assert.InRange(layouts[1].Lines, 3, 4);
        Assert.Equal(layouts[1].Lines * 60 * 1.15, layouts[1].Height, 1);
        Assert.True(layouts[2].Width > 300);
    }
}
