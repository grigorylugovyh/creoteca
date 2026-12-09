using Creoteca.Render.Capture;
using Creoteca.Render.Layout;
using Creoteca.Render.Model;

namespace Creoteca.Render.Tests;

public class LayoutSolverTests
{
    static readonly IReadOnlyList<string> Steps = ["step-1", "step-2"];

    static readonly IReadOnlyList<LayoutItem> Items =
    [
        new("bg", ["step-1", "step-2"], Bleed: true),
        new("title", ["step-1"], "Фото украли без разрешения? Защитим права", "t-heading"),
        new("card", ["step-1", "step-2"]),
        new("badge", ["step-1"], "без лицензии", AttachTo: "card"),
        new("caption", ["step-2"], "Реально взыскать 50–500 тыс. ₽"),
        new("tight", ["step-2"], "Очень длинная строка, которая никак не поместится в маленькую рамку"),
    ];

    const string Css = """
        .t-heading { font: 700 6cqw/1.15 "Manrope"; }
        .safe { display: flex; flex-direction: column; gap: 4cqh; padding: 3cqw; }
        .step-2 .safe { justify-content: flex-end; }
        [data-slot="card"] { width: 50cqw; aspect-ratio: 4 / 3; }
        [data-slot="badge"] { top: 0; right: 0; font: 700 3cqw/1.15 "Inter"; }
        [data-slot="caption"] { font: 400 4cqw/1.15 "Inter"; }
        [data-slot="tight"] { width: 20cqw; height: 5cqh; font: 400 4cqw/1.15 "Inter"; }
        @container frame (aspect-ratio < 0.9) { [data-slot="card"] { width: 80cqw; } }
        """;

    static async Task<IReadOnlyList<LayoutBox>> Solve(string format)
    {
        var target = TestTargets.Get("yandex-direct", format, 15);
        await using var session = await PlayerSession.OpenCompositionAsync(new Composition(format, 15, "", "", "Creative.timeline(() => {});"), Repo.Path("fixtures/scenes"), target);
        return await LayoutSolver.SolveAsync(session, Steps, Items, Css);
    }

    static LayoutBox Box(IReadOnlyList<LayoutBox> boxes, string id, string step) => boxes.Single(b => b.Id == id && b.Step == step);

    [Fact]
    public async Task BrowserLaysOutThePlanForEachFormat()
    {
        var square = await Solve("1x1");
        var tall = await Solve("9x16");

        Assert.Equal(new LayoutBox("bg", "step-1", 0, 0, 1080, 1080, 16, 0, false), Box(square, "bg", "step-1") with { FontSize = 16 });
        var title = Box(square, "title", "step-1");
        Assert.Equal(108 + 32.4, title.X, 1);
        Assert.Equal(64.8, title.FontSize, 1);
        Assert.Equal(3, title.Lines);
        Assert.False(title.Overflow);
        var card = Box(square, "card", "step-1");
        Assert.Equal(540, card.Width, 1);
        Assert.True(card.Y > title.Y + title.Height);
        var badge = Box(square, "badge", "step-1");
        Assert.Equal(card.X + card.Width, badge.X + badge.Width, 1);
        Assert.Equal(card.Y, badge.Y, 1);
        Assert.Equal(810 - 32.4, Box(square, "tight", "step-2").Y + Box(square, "tight", "step-2").Height, 1);
        Assert.True(Box(square, "tight", "step-2").Overflow);
        Assert.False(Box(square, "caption", "step-2").Overflow);

        Assert.InRange(Box(tall, "card", "step-1").Width, 780, 864);
        Assert.InRange(Box(tall, "tight", "step-2").Y + Box(tall, "tight", "step-2").Height, 1400, 1440);
        Assert.DoesNotContain(tall, b => b.Id == "title" && b.Step == "step-2");
    }

    [Fact]
    public async Task StepSlightlyTallerThanTheSafeZoneIsScaledDownToFitIt()
    {
        var target = TestTargets.Get("yandex-direct", "1x1", 15);
        await using var session = await PlayerSession.OpenCompositionAsync(new Composition("1x1", 15, "", "", "Creative.timeline(() => {});"), Repo.Path("fixtures/scenes"), target);
        IReadOnlyList<LayoutItem> items = [new("a", ["step-1"], "Один"), new("b", ["step-1"], "Два"), new("c", ["step-1"], "Три"), new("x", ["step-2"], "Один"), new("y", ["step-2"], "Два"), new("z", ["step-2"], "Три")];
        const string css = """
            .safe { display: flex; flex-direction: column; justify-content: center; gap: 4cqh; }
            [data-slot] { font: 400 20cqh/1.15 "Inter"; }
            .step-2 [data-slot] { font-size: 30cqh; }
            """;

        var boxes = await LayoutSolver.SolveAsync(session, ["step-1", "step-2"], items, css);

        var fitted = boxes.Where(b => b.Step == "step-1").ToList();
        Assert.All(fitted, b => Assert.InRange(b.Y, 0, 810 - b.Height + 0.5));
        Assert.All(fitted, b => Assert.InRange(b.FontSize, 200, 215));
        Assert.All(fitted, b => Assert.Equal(b.FontSize * 1.15, b.Height, 0));
        Assert.All(fitted, b => Assert.False(b.Overflow));
        var squeezed = boxes.Where(b => b.Step == "step-2").ToList();
        Assert.All(squeezed, b => Assert.InRange(b.Y, 0, 810 - b.Height + 0.5));
        Assert.All(squeezed, b => Assert.True(b.FontSize < 324));
    }

    static async Task<IReadOnlyList<LayoutBox>> One(IReadOnlyList<LayoutItem> items, string css, string format = "1x1")
    {
        var target = TestTargets.Get("yandex-direct", format, 15);
        await using var session = await PlayerSession.OpenCompositionAsync(new Composition(format, 15, "", "", "Creative.timeline(() => {});"), Repo.Path("fixtures/scenes"), target);
        return await LayoutSolver.SolveAsync(session, ["step-1"], items, css);
    }

    [Fact]
    public async Task StepThatFillsLittleOfTheZoneIsEnlarged()
    {
        var boxes = await One([new("card", ["step-1"]), new("t", ["step-1"], "Разбираемся", MinFont: 40, MaxLines: 1)],
            """.safe { display: flex; flex-direction: column; justify-content: center; align-items: center; gap: 1cqh; } [data-slot="card"] { width: 20cqw; aspect-ratio: 1; } [data-slot="t"] { font: 400 4cqw/1.15 "Inter"; }""", "9x16");

        var card = boxes.Single(b => b.Id == "card");
        var t = boxes.Single(b => b.Id == "t");
        Assert.True(card.Width > 216 * 1.5, $"{card.Width}");
        Assert.True(t.FontSize > 43.2 * 1.5, $"{t.FontSize}");
        Assert.All(boxes, b => Assert.InRange(b.X, 108 - 0.5, 972 - b.Width + 0.5));
        Assert.All(boxes, b => Assert.InRange(b.Y, -0.5, 1440 - b.Height + 0.5));
    }

    [Fact]
    public async Task StepWithTextSettledAtTheMinimumIsStillEnlarged()
    {
        var boxes = await One([new("card", ["step-1"]), new("t", ["step-1"], "Стоимость определяется индивидуально: оставьте заявку", MinFont: 40, MaxLines: 1)],
            """.safe { display: flex; flex-direction: column; justify-content: center; align-items: center; gap: 1cqh; } [data-slot="card"] { width: 20cqw; aspect-ratio: 1; } [data-slot="t"] { width: 30cqw; font: 400 4cqw/1.15 "Inter"; }""", "9x16");

        var t = boxes.Single(b => b.Id == "t");
        Assert.True(boxes.Single(b => b.Id == "card").Width > 216 * 1.2);
        Assert.True(t.Settled);
        Assert.True(t.FontSize > 40);
    }

    [Fact]
    public async Task EnlargingStopsAtTheMaxWidthOfAnElement()
    {
        var boxes = await One([new("logo", ["step-1"], MaxWidth: 260), new("t", ["step-1"], "Бюро", MinFont: 40, MaxLines: 1)],
            """.safe { display: flex; flex-direction: column; justify-content: center; align-items: center; } [data-slot="logo"] { width: 20cqw; aspect-ratio: 1; } [data-slot="t"] { font: 400 4cqw/1.15 "Inter"; }""", "9x16");

        Assert.InRange(boxes.Single(b => b.Id == "logo").Width, 216, 260.5);
    }

    [Fact]
    public async Task PictureThatIsNeverCroppedKeepsItsProportionsWhateverTheLayoutSays()
    {
        var boxes = await One([new("logo", ["step-1"], Ratio: 6), new("t", ["step-1"], "Бюро", MinFont: 40, MaxLines: 1)],
            """.safe { display: flex; flex-direction: column; justify-content: center; align-items: center; } [data-slot="logo"] { width: 60cqw; aspect-ratio: 4 / 1; } [data-slot="t"] { font: 400 6cqw/1.15 "Inter"; }""");

        var logo = boxes.Single(b => b.Id == "logo");
        Assert.Equal(6, logo.Width / logo.Height, 1);
    }

    [Fact]
    public async Task StepThatFillsTheZoneKeepsItsSize()
    {
        var boxes = await One([new("card", ["step-1"])],
            """.safe { display: flex; justify-content: center; align-items: center; } [data-slot="card"] { width: 60cqw; aspect-ratio: 1; }""");

        Assert.Equal(648, boxes.Single().Width, 1);
    }

    [Fact]
    public async Task TextShrinksToItsMaxLines()
    {
        var boxes = await One([new("t", ["step-1"], "Регулярно приезжаем и поддерживаем идеальный вид", MinFont: 40, MaxLines: 2), new("card", ["step-1"])],
            """.safe { display: flex; flex-direction: column; justify-content: center; } [data-slot="t"] { font: 700 12cqw/1.15 "Manrope"; } [data-slot="card"] { width: 80cqw; height: 40cqh; }""");

        var t = boxes.Single(b => b.Id == "t");
        Assert.Equal(2, t.Lines);
        Assert.InRange(t.FontSize, 40, 129);
        Assert.False(t.Overflow);
    }

    [Fact]
    public async Task SmallTextGrowsToTheMinimum()
    {
        var boxes = await One([new("t", ["step-1"], "от 4 000 ₽", MinFont: 44, MaxLines: 1), new("card", ["step-1"])],
            """[data-slot="t"] { font: 400 3cqw/1.15 "Inter"; } [data-slot="card"] { width: 80cqw; height: 50cqh; }""");

        Assert.Equal(44, boxes.Single(b => b.Id == "t").FontSize, 1);
    }

    [Fact]
    public async Task SmallTextGrowsToItsGoalWhenItFits()
    {
        var boxes = await One([new("t", ["step-1"], "уже взыскано", MinFont: 40, MaxLines: 1, GoalFont: 56), new("card", ["step-1"])],
            """[data-slot="t"] { font: 400 3cqw/1.15 "Inter"; } [data-slot="card"] { width: 80cqw; height: 50cqh; }""");

        Assert.Equal(56, boxes.Single(b => b.Id == "t").FontSize, 1);
    }

    [Fact]
    public async Task GoalGivesWayToTheLineLimit()
    {
        var boxes = await One([new("t", ["step-1"], "Средний размер компенсации", MinFont: 40, MaxLines: 1, GoalFont: 56), new("card", ["step-1"])],
            """[data-slot="t"] { font: 400 3cqw/1.15 "Inter"; max-width: 60cqw; } [data-slot="card"] { width: 80cqw; height: 50cqh; }""");

        var t = boxes.Single(b => b.Id == "t");
        Assert.InRange(t.FontSize, 40, 55);
        Assert.Equal(1, t.Lines);
    }

    [Fact]
    public async Task TextThatCannotFitStaysAtTheMinimumWithMoreLines()
    {
        var boxes = await One([new("t", ["step-1"], "Стоимость определяется индивидуально: оставьте заявку на выездную консультацию", MinFont: 40, MaxLines: 1), new("card", ["step-1"])],
            """[data-slot="t"] { font: 400 8cqw/1.15 "Inter"; } [data-slot="card"] { width: 80cqw; height: 40cqh; }""");

        var t = boxes.Single(b => b.Id == "t");
        Assert.Equal(40, t.FontSize, 1);
        Assert.True(t.Lines > 1);
        Assert.True(t.Settled);
    }

    [Fact]
    public async Task CanvasPictureGoesBeyondTheFrameWithoutShrinkingText()
    {
        var boxes = await One([new("card", ["step-1"], Canvas: true), new("t", ["step-1"], "Используют работы?", MinFont: 40, MaxLines: 2)],
            """.canvas { display: flex; justify-content: center; align-items: flex-end; } .safe { display: flex; align-items: flex-start; } [data-slot="card"] { width: 120cqw; aspect-ratio: 1; margin-bottom: -40cqh; } [data-slot="t"] { font: 700 8cqw/1.15 "Manrope"; }""");

        var card = boxes.Single(b => b.Id == "card");
        var t = boxes.Single(b => b.Id == "t");
        Assert.Equal(1296, card.Width, 1);
        Assert.True(card.Y < 0 || card.Y + card.Height > 1080, $"{card.Y}..{card.Y + card.Height}");
        Assert.Equal(86.4, t.FontSize, 1);
        Assert.InRange(t.Y, -0.5, 810 - t.Height + 0.5);
    }

    [Fact]
    public async Task SmallCanvasPictureGrowsToItsMinimumSide()
    {
        var boxes = await One([new("hero", ["step-1"], Canvas: true, MinSide: 486), new("t", ["step-1"], "Взыщем без вас", MinFont: 40, MaxLines: 2)],
            """.canvas { display: flex; justify-content: center; align-items: center; } [data-slot="hero"] { width: 20cqw; aspect-ratio: 4 / 5; } [data-slot="t"] { font: 700 6cqw/1.15 "Manrope"; }""");

        var hero = boxes.Single(b => b.Id == "hero");
        Assert.InRange(hero.Width, 485.5, 490);
        Assert.Equal(hero.Width * 5 / 4, hero.Height, 0);
        Assert.Equal(64.8, boxes.Single(b => b.Id == "t").FontSize, 1);
    }

    [Fact]
    public async Task MarkOnACanvasPictureStaysInsideTheSafeZone()
    {
        var boxes = await One([new("card", ["step-1"], Canvas: true), new("stamp", ["step-1"], "НАРУШЕНИЕ", AttachTo: "card", MinFont: 40, MaxLines: 1)],
            """.canvas { display: flex; justify-content: center; align-items: flex-end; } [data-slot="card"] { width: 60cqw; aspect-ratio: 1; } [data-slot="stamp"] { bottom: 0; left: 0; font: 700 4cqw/1.15 "Manrope"; }""");

        var stamp = boxes.Single(b => b.Id == "stamp");
        var card = boxes.Single(b => b.Id == "card");
        Assert.Equal(648, card.Width, 1);
        Assert.Equal(1080, card.Y + card.Height, 1);
        Assert.InRange(stamp.Y + stamp.Height, 0, 810.5);
        Assert.InRange(stamp.X, card.X - 0.5, card.X + card.Width);
        Assert.Equal(43.2, stamp.FontSize, 1);
    }

    [Fact]
    public async Task PicturesShrinkWhenTextIsAlreadyAtItsMinimum()
    {
        var boxes = await One([new("a", ["step-1"], "Один", MinFont: 40), new("card", ["step-1"]), new("b", ["step-1"], "Два", MinFont: 40)],
            """.safe { display: flex; flex-direction: column; gap: 2cqh; } [data-slot="a"], [data-slot="b"] { font: 400 40px/1.15 "Inter"; } [data-slot="card"] { width: 80cqw; aspect-ratio: 1; }""");

        Assert.All(boxes, b => Assert.InRange(b.Y + b.Height, 0, 810.5));
        Assert.All(boxes.Where(b => b.Id != "card"), b => Assert.Equal(40, b.FontSize, 1));
        Assert.True(boxes.Single(b => b.Id == "card").Width < 864 * 0.8);
    }
}
