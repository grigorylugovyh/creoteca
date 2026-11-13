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
        Assert.Equal(324, boxes.Single(b => b.Id == "x").FontSize, 1);
    }
}
