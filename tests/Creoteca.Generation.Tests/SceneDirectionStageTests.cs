using System.Text.Json.Nodes;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Xunit;

namespace Creoteca.Generation.Tests;

public class SceneDirectionStageTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    static readonly Creoteca.Render.Capture.RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["1x1"], [30]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

    static readonly SiteFacts Facts = new(
        "https://3-day.ru/", "landing", "Третий день", "ru", "Уход за растениями в офисе",
        [], [], [], "дружелюбный", [], null, [], [], new SitePalette("#1F3A2B", "#F3F0E6", "#8CC26F"), "logo",
        [
            new SiteAsset("image-19", "image", "content", "assets/photo-greenhouse.jpg", "офис", 1600, 900, null),
            new SiteAsset("image-16", "image", "content", "assets/gallery-1.jpg", "команда", 1200, 800, null),
            new SiteAsset("logo", "svg", "logo", "assets/leaf-logo.svg", "логотип", 200, 200, null),
        ],
        Repo.Path("fixtures/scenes"),
        Figures: [new SiteFigure("от 1 000 ₽", "price", "Онлайн-консультация", "Онлайн-консультация от 1 000 ₽", false)]);

    static readonly Brief Brief = new(ProductName: "Третий день", Contacts: BriefContacts.From(Facts) with { Emails = ["hello@3-day.ru"] });

    static readonly VideoScript Script = new("concept-1",
    [
        new("s1", "hook", "Листья в офисе желтеют?", "", [], null, 2.5, ""),
        new("s2", "benefit", "Разберём, почему растения грустят", "", [], null, 4, ""),
        new("s3", "proof", "Смотрим свет, полив и почву", "", [], null, 3.5, ""),
        new("s4", "proof", "Пишем понятную инструкцию", "", [], null, 4, ""),
        new("s5", "proof", "Работаем по договору и счёту", "", [], null, 4, ""),
        new("s6", "proof", "Каждый месяц — письменный отчёт", "", [], null, 3.5, ""),
        new("s7", "offer", "Онлайн-консультация от 1 000 ₽", "", [], null, 4.5, ""),
        new("s8", "brand", "Третий день", "", [], null, 4, ""),
    ]);

    static readonly HashSet<string> Short = ["s1", "s2", "s7", "s8"];

    static string Reply => File.ReadAllText(Repo.Path("fixtures/fake-llm/direction-scenes.txt"));

    static string Changed(Action<JsonObject> change)
    {
        var reply = JsonNode.Parse(Reply)!.AsObject();
        change(reply);
        return reply.ToJsonString();
    }

    static JsonObject Element(JsonObject plan, string id) =>
        plan["scenes"]!.AsArray().SelectMany(s => s!["elements"]!.AsArray()).Single(e => (string)e!["id"]! == id)!.AsObject();

    static (SceneDirectionStage Stage, RunStore Runs) Create(FakeChatClient chat)
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        return (new SceneDirectionStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts), runs);
    }

    static Task<StageResult<SceneProject>> Run(SceneDirectionStage stage) =>
        stage.RunAsync(Facts, Brief, Script, Short, Target, "run-script", Model);

    static async Task<string> FixAfter(Action<JsonObject> breakIt)
    {
        var chat = new FakeChatClient(Changed(breakIt), Reply);
        var (stage, _) = Create(chat);
        var result = await Run(stage);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        return chat.Calls[1].Messages[^1].Text!;
    }

    [Fact]
    public async Task DirectsScenesAndSavesTheProject()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, runs) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        var project = Path.Combine(runs.Root, result.RunId, "project");
        var saved = SceneProject.Load(Path.Combine(project, SceneProject.FileName));
        Assert.Equal("assets/photo-greenhouse.jpg", saved.Assets["image-19"]);
        Assert.True(File.Exists(Path.Combine(project, "assets", "photo-greenhouse.jpg")));
        Assert.True(File.Exists(Path.Combine(project, "assets", "leaf-logo.svg")));
        Assert.Equal("figure", saved.Plan.Scenes.SelectMany(s => s.Elements).Single(e => e.Id == "offer-price").Font);
        Assert.Equal(DirectionStage.DefaultFigureFont, saved.Plan.Fonts.Figure);
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains(SceneChecks.Rules[0].Text, prompt);
        Assert.Contains(".safe в 9x16", prompt);
        Assert.Contains("- s1: Листья в офисе желтеют? — входит в 15 с", prompt);
        Assert.Contains("- s3: Смотрим свет, полив и почву — только в 30 с", prompt);
        Assert.Contains("slideUp", prompt);
        Assert.Contains("crossfade", prompt);
        Assert.DoesNotContain("speed-streak", prompt);
    }

    [Fact]
    public async Task PriceDoesNotCountUpThroughNumbersThatAreNotOnTheSite()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, runs) = Create(chat);

        var result = await Run(stage);

        var price = result.Value!.Plan.Scenes.SelectMany(s => s.Elements).Single(e => e.Id == "offer-price");
        Assert.Equal("fade", price.Enter!.Preset);
        Assert.Contains(result.Warnings!, w => w.Contains("#offer-price") && w.Contains("numberCountUp"));
    }

    [Fact]
    public void EveryRuleIsInThePrompt()
    {
        var prompt = Prompts.Latest("direction", "scenes").Body;
        Assert.Contains("{{rules}}", prompt);
        foreach (var rule in SceneDirectionStage.Rules(Target))
            Assert.False(string.IsNullOrWhiteSpace(rule.Text), rule.Code);
        Assert.Contains(SceneDirectionStage.Rules(Target), r => r.Code == "scenes.asset");
        Assert.Contains(SceneDirectionStage.Rules(Target), r => r.Code == "plan.finale");
        Assert.Contains(SceneDirectionStage.Rules(Target), r => r.Code == "scenes.hook");
    }

    [Fact]
    public void ShortStepsAreTheLinesOfTheConceptMarkedShort()
    {
        var concept = new Concept("c1", "", "", "", "", "", Lines:
        [
            new("Листья в офисе желтеют?", true),
            new("Смотрим свет, полив и почву", false),
            new("Онлайн-консультация от 1 000 ₽", true),
        ]);

        var steps = SceneDirectionStage.ShortSteps(concept, Script);

        Assert.Equal(["s1", "s7"], steps.Order());
    }

    [Fact]
    public void WithoutConceptLinesEveryStepIsShort() =>
        Assert.Equal(Script.Steps.Count, SceneDirectionStage.ShortSteps(new Concept("c1", "", "", "", "", ""), Script).Count);

    [Fact]
    public async Task SceneCheckErrorGoesBackToTheModel() =>
        Assert.Contains("/scenes/0/duration", await FixAfter(p => p["scenes"]![0]!["duration"] = 4));

    [Fact]
    public async Task PosterWithoutTheLogoGoesBack() =>
        Assert.Contains("logo", await FixAfter(p =>
        {
            var poster = p["scenes"]![5]!["elements"]!.AsArray();
            poster.Remove(poster.Single(e => (string)e!["id"]! == "poster-logo"));
        }));

    [Fact]
    public async Task FigureWithWordsGoesBack() =>
        Assert.Contains("/scenes/4/elements/0/text", await FixAfter(p => Element(p, "offer-price")["text"] = "от 1 000 ₽ за консультацию"));

    [Fact]
    public async Task UnknownSiteAssetGoesBack() =>
        Assert.Contains("image-99", await FixAfter(p => Element(p, "team-photo")["asset"] = "image-99"));

    [Fact]
    public async Task DeviceThatNeedsItsOwnCodeGoesBack() =>
        Assert.Contains("tape", await FixAfter(p => p["devices"]![0]!["id"] = "tape"));

    [Fact]
    public async Task OversizedTextIsFittedByCodeWithoutTheModel()
    {
        var chat = new FakeChatClient(Changed(p => p["scenes"]![0]!["layout"] = p["scenes"]![0]!["layout"]!.GetValue<string>().Replace("font-size: 7cqw", "font-size: 30cqw")));
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task LayoutThatCodeCannotFixGoesBackWithSceneAndFormat()
    {
        var message = await FixAfter(p => p["scenes"]![0]!["layout"] = p["scenes"]![0]!["layout"]!.GetValue<string>().Replace("width: 40cqw; aspect-ratio: 4 / 5;", ""));

        Assert.Contains("/scenes/0", message);
        Assert.Contains("[1x1]", message);
        Assert.Contains("hook-leaf", message);
    }

    [Fact]
    public async Task OtherContactsGoBack() =>
        Assert.Contains("hello@3-day.ru", await FixAfter(p => Element(p, "team-report")["text"] = "Пишите hello@3-day.ru"),
            StringComparison.Ordinal);
}
