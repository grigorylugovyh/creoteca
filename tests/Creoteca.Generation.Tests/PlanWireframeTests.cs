using Creoteca.Generation.Ingest;
using Creoteca.Generation.Stages;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Generation.Tests;

public class PlanWireframeTests
{
    static readonly RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["9x16"], [15]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

    static readonly SiteFacts Facts = new(
        "https://green.example.com/", "landing", "Зелёный дом", "ru", "Растения, которые не нужно спасать",
        [], ["Гарантия 30 дней"], [], "дружелюбный", [new SitePrice("Доставка", 490, "RUB", null)], null,
        ["Подобрать растение"], [], new SitePalette("#0F2A1F", "#F4F7F2", "#7BD389"), "image-1",
        [new SiteAsset("image-2", "image", "content", "assets/photo-greenhouse.jpg", "Оранжерея", 1600, 1200, null)],
        Repo.Path("fixtures/scenes"));

    [Fact]
    public void SheetShowsTheStartMiddleAndEndOfEachBeatAndEveryChange()
    {
        List<StoryboardFrame> beats = [new("hook", "", "", 0, 2.5), new("benefit", "", "", 2.5, 8), new("poster", "", "", 8, 15)];

        Assert.Equal([0.5, 1.3, 2.4, 2.5, 3.0, 5.3, 7.9, 8.0, 8.5, 11.5, 14.9], PlanWireframe.Times(Target, beats));
    }

    [Fact]
    public void SheetFallsBackToEvenFramesWithoutBeatTimes()
    {
        Assert.Equal(PlanWireframe.Times(Target), PlanWireframe.Times(Target, [new("hook", "", "")]));
    }

    static readonly CreativeDirection Direction = new(
        "Лист зеленеет", "лист", "спокойно", new("#0F2A1F", "#F4F7F2", "#7BD389"), new("Manrope", "Inter"),
        "мягко", "лист у цены", [new("carry", "связь", "step-1")],
        [new("step-1", "вопрос", "растворение", 0, 5), new("step-2", "фото", "финал", 5, 15)],
        Elements:
        [
            new("hook", "вопрос", "ситуация", null, new(0, "стоит", 0), new(4, "растворяется", 0.3), Text: "Листья желтеют?", Box: new(120, 400, 800, 200), Font: "heading", FontSize: 80, MaxLines: 2, Layer: 3, Gaps: [new(2, 3)]),
            new("photo", "фото оранжереи image-2", "доказательство", null, new(5, "проявляется", 0.5), Box: new(120, 700, 840, 600), Layer: 1),
            new("leaf", "нарисованный лист", "мотив", null, new(5, "проявляется", 0.5), Box: new(700, 400, 200, 200), Layer: 2),
        ]);

    [Fact]
    public async Task WireframeShowsPlanElementsInTheirBoxesAndTimes()
    {
        var project = Path.Combine(Path.GetTempPath(), $"creoteca-wire-{Guid.NewGuid():N}");

        var composition = PlanWireframe.Build(Direction, Facts, Target, project);

        await using var session = await PlayerSession.OpenCompositionAsync(composition, project, Target);
        Assert.Contains((await session.InspectAsync(1)), t => t.Id == "hook" && t.Opacity > 0.9 && Math.Abs(t.X - 120) < 1);
        Assert.DoesNotContain((await session.InspectAsync(6)), t => t.Id == "hook" && t.Opacity > 0.1);
        Assert.Equal(1, await session.EvaluateAsync<int>("() => document.querySelectorAll('[data-id=photo] img').length"));
        Assert.True(File.Exists(Path.Combine(project, "assets", "photo-greenhouse.jpg")));
        Assert.Equal(0, (await session.PlacementAsync("leaf", 6))!.X - 700, 1);
        Assert.DoesNotContain((await session.InspectAsync(2.5)), t => t.Id == "hook" && t.Opacity > 0.1);
        Assert.Contains((await session.InspectAsync(3.5)), t => t.Id == "hook" && t.Opacity > 0.9);

        var sheet = await PlanWireframe.SheetAsync(Direction, Facts, Target, project);
        Assert.True(sheet.Length > 1000);
    }

    [Fact]
    public async Task FadingTextIsHiddenOnItsWayAndGlidingTextShowsWhereItGoes()
    {
        var project = Path.Combine(Path.GetTempPath(), $"creoteca-wire-{Guid.NewGuid():N}");
        var direction = Direction with
        {
            Elements =
            [
                new("price", "цена", "оффер", null, new(0, "стоит", 0), Changes: [new(6, "переезд", new(120, 400, 800, 120), 0.8, true)], Text: "490 ₽", Box: new(120, 1200, 800, 120), Font: "heading", FontSize: 80, MaxLines: 1, Layer: 3),
                new("label", "подпись", "оффер", null, new(0, "стоит", 0), Changes: [new(6, "переезд", new(120, 1000, 800, 80), 0.8)], Text: "Доставка", Box: new(120, 1100, 800, 80), Font: "body", FontSize: 60, MaxLines: 1, Layer: 3),
            ],
        };

        var composition = PlanWireframe.Build(direction, Facts, Target, project);

        await using var session = await PlayerSession.OpenCompositionAsync(composition, project, Target);
        Assert.DoesNotContain(await session.InspectAsync(6.5), t => t.Id == "price" && t.Opacity > 0.1);
        Assert.Contains(await session.InspectAsync(7), t => t.Id == "price" && t.Opacity > 0.9 && Math.Abs(t.Y - 400) < 15);
        Assert.Contains(await session.InspectAsync(6.5), t => t.Id == "label" && Math.Abs(t.Y - 1000) < 15);
    }

    [Fact]
    public void StripOfSitePhotosIsARowAndTheBackdropHasNoLabel()
    {
        var project = Path.Combine(Path.GetTempPath(), $"creoteca-wire-{Guid.NewGuid():N}");
        var facts = Facts with { Assets = [.. Facts.Assets, new SiteAsset("image-3", "image", "content", "assets/photo-greenhouse.jpg", "Оранжерея", 1600, 1200, null)] };
        var direction = Direction with
        {
            Elements =
            [
                new("strip", "лента миниатюр image-2 и image-3", "совпадение", null, new(0, "стоит", 0), Box: new(120, 700, 840, 300), Layer: 1),
                new("glow", "мягкое свечение за всем кадром", "фон", null, new(0, "стоит", 0), Box: new(0, 0, 1080, 1920), Layer: 0),
            ],
        };

        var composition = PlanWireframe.Build(direction, facts, Target, project);

        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(composition.Html, "<img "));
        Assert.DoesNotContain("мягкое свечение", composition.Html);
    }
}
