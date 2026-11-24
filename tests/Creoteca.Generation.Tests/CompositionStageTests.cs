using Microsoft.Extensions.AI;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Generation.Tests;

public class CompositionStageTests
{
    const string Model = "anthropic/claude-sonnet-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    static readonly Creoteca.Render.Capture.RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["9x16"], [15]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

    static readonly SiteFacts Facts = new(
        "https://green.example.com/", "landing", "Зелёный дом", "ru", "Растения, которые не нужно спасать",
        [], ["Гарантия 30 дней"], [], "дружелюбный", [new SitePrice("Доставка", 490, "RUB", null)], null,
        ["Подобрать растение"], [], new SitePalette("#0F2A1F", "#F4F7F2", "#7BD389"), "image-1",
        [
            new SiteAsset("image-1", "svg", "logo", "assets/leaf-logo.svg", "Зелёный дом", null, null, null),
            new SiteAsset("image-2", "image", "content", "assets/photo-greenhouse.jpg", "Оранжерея", 1600, 1200, null),
        ],
        Repo.Path("fixtures/scenes"));

    static readonly Brief Brief = new(
        Product: new("Зелёный дом", "Растения с доставкой"),
        MainOffer: new("Доставка 490 ₽", 490, "RUB"),
        CallToAction: new("подобрать растение", "Подобрать растение"));

    static readonly VideoScript Script = new("concept-1",
    [
        new("step-1", "hook", "Листья желтеют?", "Крупный вопрос на тёмном фоне", [], null, 3, "тревога"),
        new("step-2", "offer", "от 490 ₽", "Цена считается вниз", ["image-2"], null, 6, "облегчение"),
        new("step-3", "cta", "Подобрать растение", "Бренд и кнопка", [], null, 4, "решимость"),
    ])
    {
        FirstFrame = new("Листья желтеют?", "Жёлтый лист", "Растения болеют"),
    };

    static string Part(string extension) => File.ReadAllText(Repo.Path($"fixtures/compositions/sample.{extension}"));

    static string Reply(string html = "", string css = "", string js = "") =>
        $"Композиция:\n\n```html\n{Part("html")}{html}\n```\n\n```css\n{Part("css")}{css}\n```\n\n```js\n{Part("js")}{js}\n```\n";

    static (CompositionStage Stage, RunStore Runs) Create(FakeChatClient chat)
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        return (new CompositionStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts), runs);
    }

    [Fact]
    public async Task ComposerSeesPhotosUsedByScript()
    {
        var chat = new FakeChatClient(Reply());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        var message = chat.Calls[0].Messages[0];
        var image = Assert.Single(message.Contents.OfType<DataContent>());
        Assert.Equal("image/jpeg", image.MediaType);
        Assert.Equal(File.ReadAllBytes(Repo.Path("fixtures/scenes/assets/photo-greenhouse.jpg")), image.Data.ToArray());
        Assert.Contains("1. image-2 (assets/photo-greenhouse.jpg)", message.Text);
    }

    [Fact]
    public async Task AcceptsCompositionAndSavesItWithAssets()
    {
        var chat = new FakeChatClient(Reply());
        var (stage, runs) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var composition = Composition.Parse(File.ReadAllText(Path.Combine(result.Value!.ProjectDirectory, "composition.json")));
        Assert.Equal("9x16", composition.Format);
        Assert.Equal(15, composition.Duration);
        Assert.Contains("Creative.timeline", composition.Js);
        Assert.True(File.Exists(Path.Combine(result.Value.ProjectDirectory, "assets", "photo-greenhouse.jpg")));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Листья желтеют?", prompt);
        Assert.Contains("assets/photo-greenhouse.jpg", prompt);
        Assert.Contains("x 108–864", prompt);
        Assert.Contains(Creoteca.Render.Validation.HardRules.Text(Creoteca.Render.Validation.HardRules.Composition(Target)), prompt);
        Assert.DoesNotContain("90–160 px", prompt);
        Assert.NotNull(chat.Calls[0].Options!.MaxOutputTokens);
        var raw = Assert.IsType<OpenAI.Chat.ChatCompletionOptions>(chat.Calls[0].Options!.RawRepresentationFactory!(chat));
        Assert.Equal(OpenAI.Chat.ChatReasoningEffortLevel.Low, raw.ReasoningEffortLevel);
        Assert.True(File.Exists(Path.Combine(runs.Root, result.RunId, "composition.json")));
    }

    [Fact]
    public async Task MissingCodeBlockIsSentBack()
    {
        var chat = new FakeChatClient(Reply().Replace("```js", "```text"), Reply());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("```js", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task BrokenCodeGoesBackToTheModel()
    {
        var chat = new FakeChatClient(Reply(js: "throw new Error('boom');"), Reply());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("composition.error", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task QualityFindingsAreAReportWithoutARetry()
    {
        var chat = new FakeChatClient(Reply(css: ".cta { font-size: 24px; }"));
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains(result.Warnings!, w => w.Contains("#cta: text.small"));
    }

    [Fact]
    public async Task FinaleMustShowBrandOfferPriceAndButton()
    {
        var chat = new FakeChatClient(Reply(js: "Creative.timeline((tl) => { tl.to('.price', { opacity: 0, duration: 0.3 }, 12); });"), Reply());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("490", fix);
        Assert.Contains("finale", fix);
    }

    [Fact]
    public async Task FinaleMustShowTheOfferTerms()
    {
        var chat = new FakeChatClient(Reply(), Reply(), Reply());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief with { MainOffer = Brief.MainOffer! with { Terms = "первая доставка, далее 590 ₽" } }, Script, Target, "run-script", Model);

        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("offer terms \"первая доставка, далее 590 ₽\"", fix);
        Assert.Contains("590", fix);
    }

    [Fact]
    public async Task OfferTermsMayBeShortenedWhenEveryNumberIsShown()
    {
        var chat = new FakeChatClient(Reply());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief with { MainOffer = Brief.MainOffer! with { Terms = "при заказе на сайте, доставка 490 рублей" } }, Script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task ScriptTextNotShownIsANoteNotARetry()
    {
        var script = Script with { Steps = [Script.Steps[0], Script.Steps[1] with { ScreenText = "Гарантия 30 дней на растения" }, Script.Steps[2]] };
        var chat = new FakeChatClient(Reply());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains(result.Warnings!, w => w.Contains("step-2") && w.Contains("Гарантия 30 дней на растения"));
        Assert.DoesNotContain(result.Warnings!, w => w.StartsWith("step-1"));
    }

    [Fact]
    public async Task ReasoningEffortCanBeChosenPerRun()
    {
        var chat = new FakeChatClient(Reply());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model, reasoningEffort: "low");

        var raw = Assert.IsType<OpenAI.Chat.ChatCompletionOptions>(chat.Calls[0].Options!.RawRepresentationFactory!(chat));
        Assert.Equal(OpenAI.Chat.ChatReasoningEffortLevel.Low, raw.ReasoningEffortLevel);
    }

    [Fact]
    public async Task BrandLogoCountsAsBrandInFinale()
    {
        var logo = Reply().Replace(
            "<div class=\"brand\" data-id=\"brand\" data-role=\"brand\">Зелёный дом</div>",
            "<svg class=\"brand\" data-id=\"brand\" data-role=\"brand\" viewBox=\"0 0 10 2\"><rect width=\"10\" height=\"2\" fill=\"#7BD389\"/></svg>");
        Assert.DoesNotContain(">Зелёный дом<", logo);
        var chat = new FakeChatClient(logo);
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task NumbersMissingFromFactsAreSentBack()
    {
        var chat = new FakeChatClient(Reply(), Reply(), Reply());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts with { Benefits = [] }, Brief, Script, Target, "run-script", Model);

        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("#ticker", fix);
        Assert.Contains("30", fix);
        Assert.DoesNotContain("990", fix);
    }

    static PlanElement Placed(string id, string? text, PlanBox box, double? size = null, int layer = 2, double enter = 0) =>
        new(id, id, "смысл", null, new(enter, "появляется", 0), Text: text, Box: box, Font: text is null ? null : "heading", FontSize: size, MaxLines: text is null ? null : 2, Layer: layer, Role: null);

    [Fact]
    public async Task LayoutComesFromThePlanNotFromTheComposerCss()
    {
        var chat = new FakeChatClient(Reply());
        var (stage, _) = Create(chat);
        var direction = Direction() with { Elements = [Placed("hook", "Листья желтеют?", new(120, 420, 800, 240), 90, 3)] };

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: direction);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("[data-id=\"hook\"]", result.Value!.Composition.Css);
        await using var session = await Creoteca.Render.Capture.PlayerSession.OpenCompositionAsync(result.Value.Composition, result.Value.ProjectDirectory, Target);
        var hook = (await session.InspectAsync(2.5)).Single(t => t.Id == "hook");
        Assert.InRange(hook.X, 119, 121);
        Assert.InRange(hook.FontSize, 89.5, 90.5);
        Assert.Contains("[data-id=\"hook\"]", chat.Calls[0].Messages[0].Text);
    }

    [Fact]
    public async Task PlanElementHiddenWhenThePlanShowsItIsSentBack()
    {
        var hidden = Reply(js: "Creative.timeline((tl) => { tl.set('[data-id=\"hook\"]', { autoAlpha: 0 }, 0); });");
        var chat = new FakeChatClient(hidden, Reply());
        var (stage, _) = Create(chat);
        var direction = Direction() with { Elements = [Placed("hook", "Листья желтеют?", new(120, 420, 800, 240), 90, 3)] };

        await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: direction);

        Assert.Contains("layout.visible", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task TranslucentPlanElementIsNotTakenForHidden()
    {
        var glow = Reply("<div data-id=\"glow\"></div>", "[data-id=\"glow\"] { background: #C9A227; opacity: 0.3; }");
        var chat = new FakeChatClient(glow);
        var (stage, _) = Create(chat);
        var direction = Direction() with { Elements = [Placed("glow", null, new(120, 900, 400, 200))] };

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: direction);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task PlanElementNestedOffItsBoxIsReported()
    {
        var nested = Reply("<div class=\"holder\"><div class=\"tag\" data-id=\"tag\">Подобрать</div></div>", ".holder { position: absolute; left: 300px; top: 1000px; width: 500px; height: 200px; }");
        var chat = new FakeChatClient(nested);
        var (stage, _) = Create(chat);
        var direction = Direction() with { Elements = [Placed("tag", "Подобрать", new(120, 580, 400, 80), 48, 3)] };

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: direction);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains(result.Warnings!, w => w.Contains("#tag") && w.Contains("layout.box"));
    }

    static CreativeDirection Direction(string heading = "Unbounded") => new(
        "Жёлтый лист снова зеленеет", "лист", "спокойная забота",
        new("#0F2A1F", "#F4F7F2", "#7BD389"), new(heading, "Manrope"),
        "мягкие вплывания", "лист превращается в цену",
        [new("carry", "лист связывает боль и решение", "step-1"), new("counter", "цена как аргумент", "step-2")],
        [new("step-1", "вопрос и лист", "лист уезжает", TransitionType: "carry"), new("step-2", "цена", "заливка", TransitionType: "color-dip"), new("step-3", "бренд", "финал", TransitionType: "hold")]);

    [Fact]
    public async Task DirectionAndOnlyChosenDevicesReachThePrompt()
    {
        var chat = new FakeChatClient(Reply());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: Direction());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Жёлтый лист снова зеленеет", prompt);
        Assert.Contains("### carry", prompt);
        Assert.Contains("### counter", prompt);
        Assert.DoesNotContain("### tape", prompt);
        Assert.Contains("### color-dip", prompt);
        Assert.DoesNotContain("### blinds", prompt);
    }

    static string Review(int score) => $$"""
        {
          "harmony": { "score": {{score}}, "comment": "" }, "flow": { "score": {{score}}, "comment": "" }, "devices": { "score": {{score}}, "comment": "" },
          "composition": { "score": {{score}}, "comment": "" }, "readability": { "score": {{score}}, "comment": "" },
          "density": { "score": {{score}}, "comment": "" }, "distinctness": { "score": {{score}}, "comment": "" },
          "fixes": [{ "target": "#price", "problem": "цена мелкая {{score}}", "fix": "сделать крупнее" }]
        }
        """;

    static CompositionLoop Loop(FakeChatClient chat)
    {
        var runner = new StageRunner(new LlmClient(chat, Catalog), new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}")));
        return new CompositionLoop(new CompositionStage(runner, Prompts), new ArtReviewStage(runner, Prompts));
    }

    [Fact]
    public async Task LoopBuildsOnceAndTheReviewOnlyReports()
    {
        var chat = new FakeChatClient(Reply(), Review(2));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.True(result.Best.Success, string.Join("; ", result.Best.Errors));
        Assert.Single(result.Rounds);
        Assert.Equal(2, result.Review!.Overall);
        Assert.Equal(2, chat.Calls.Count);
    }

    [Fact]
    public async Task CompositionGetsOneFixInPlaceAndNoFreshDraft()
    {
        var broken = Reply(js: "throw new Error('boom');");
        var chat = new FakeChatClient(broken, broken, Reply(), Review(5));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.False(result.Best.Success);
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains("composition.error", chat.Calls[1].Messages.Last().Text);
        Assert.Empty(result.Rounds);
    }

    [Fact]
    public async Task VisualDefectShipsAsAReportWithoutAFix()
    {
        var covered = Reply("<div class=\"sheet\" data-id=\"sheet\"></div>", ".sheet { left: 108px; top: 690px; width: 300px; height: 140px; background: #F4F1EA; }");
        var chat = new FakeChatClient(covered, Review(4));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.True(result.Best.Success, string.Join("; ", result.Best.Errors));
        Assert.Contains(result.Best.Warnings!, w => w.Contains("text.covered"));
        Assert.Equal(2, chat.Calls.Count);
    }

    static CreativeDirection AdaptiveTag() => Direction() with
    {
        Storyboard = [new("step-1", "вопрос", "лист уезжает", Start: 0, End: 5), new("step-2", "цена", "заливка", Start: 5, End: 10), new("step-3", "бренд", "финал", Start: 10, End: 15)],
        Elements = [new("tag", "метка", "призыв", null, new(0, "стоит", 0), new(9.6, "растворяется", 0.3), Text: "Подобрать", Font: "heading", MaxLines: 1, Layer: 3)],
        Layout = ".safe { display: flex; flex-direction: column; padding: 5cqw; } [data-slot=\"tag\"] { font-size: 5cqw; } .step-2 [data-slot=\"tag\"] { margin-top: 30cqh; }",
    };

    static string TagReply(string move) => Reply("<div class=\"tag\" data-id=\"tag\">Подобрать</div>", "", "Creative.timeline((tl, ctx) => { tl.to('[data-id=\"tag\"]', { " + move + ", duration: 0.8, ease: 'power1.inOut' }, 5); });");

    [Fact]
    public async Task AdaptiveCompositionMovesByTheLayoutOfEachFormat()
    {
        var chat = new FakeChatClient(TagReply("...ctx.to('tag', 'step-2'), transformOrigin: '0 0'"));
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: AdaptiveTag());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains("ctx.to", chat.Calls[0].Messages[0].Text);
        Assert.Contains("[data-id=\"tag\"] { position: absolute !important;", result.Value!.Composition.Css);
        Assert.Contains("step-2", result.Value.Composition.Geometry!["tag"].Keys);
    }

    [Fact]
    public async Task LongMoveBetweenStepsIsToldToTheComposerAsAFade()
    {
        var chat = new FakeChatClient(TagReply("...ctx.to('tag', 'step-2'), transformOrigin: '0 0'"));
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: AdaptiveTag());

        Assert.Contains("- #tag в step-2", chat.Calls[0].Messages[0].Text);
    }

    [Fact]
    public async Task LayingOutAnotherFormatRaisesSmallTextThereWithoutAModel()
    {
        var chat = new FakeChatClient(TagReply("...ctx.to('tag', 'step-2'), transformOrigin: '0 0'"));
        var (stage, _) = Create(chat);
        var built = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: AdaptiveTag());
        var file = Path.Combine(built.Value!.ProjectDirectory, AdaptiveComposition.FileName);
        File.WriteAllText(file, File.ReadAllText(file).Replace("font-size: 5cqw;", "font-size: 5cqw; } @container frame (aspect-ratio > 0.9) { [data-slot=\\u0022tag\\u0022] { font-size: 2cqw; }"));
        var square = RenderTargets.Resolve(new Targets(["vk"], ["1x1"], [15]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

        var (_, errors) = await AdaptiveComposition.ForFormatAsync(built.Value.ProjectDirectory, square);

        Assert.DoesNotContain(errors, e => e.Contains("#tag") && e.Contains("fontSize"));
    }

    [Fact]
    public async Task OneAdaptiveCompositionIsLaidOutForAnotherFormatWithoutAModel()
    {
        var chat = new FakeChatClient(TagReply("...ctx.to('tag', 'step-2'), transformOrigin: '0 0'"));
        var (stage, _) = Create(chat);
        var built = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: AdaptiveTag());
        var square = RenderTargets.Resolve(new Targets(["vk"], ["1x1"], [15]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

        var (composition, errors) = await AdaptiveComposition.ForFormatAsync(built.Value!.ProjectDirectory, square);

        Assert.Empty(errors);
        Assert.Equal("1x1", composition.Format);
        Assert.Equal(built.Value.Composition.Js, composition.Js);
        Assert.Equal(built.Value.Composition.Html, composition.Html);
        Assert.NotEqual(built.Value.Composition.Geometry!["tag"]["step-2"], composition.Geometry!["tag"]["step-2"]);
        await using var session = await Creoteca.Render.Capture.PlayerSession.OpenCompositionAsync(composition, built.Value.ProjectDirectory, square);
        var tag = await session.RectAsync("tag", 7);
        Assert.InRange(tag!.Y, composition.Geometry["tag"]["step-2"].Y - 1, composition.Geometry["tag"]["step-2"].Y + 1);
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task SlowMoveIntoTheStepBoxIsCheckedOnceItHasArrived()
    {
        var slow = Reply("<div class=\"tag\" data-id=\"tag\">Подобрать</div>", "", "Creative.timeline((tl, ctx) => { tl.to('[data-id=\"tag\"]', { ...ctx.to('tag', 'step-2'), transformOrigin: '0 0', duration: 1.8, ease: 'power1.inOut' }, 5); });");
        var chat = new FakeChatClient(slow);
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: AdaptiveTag());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task RotatedElementInItsBoxIsNotTakenForMisplaced()
    {
        var chat = new FakeChatClient(TagReply("...ctx.to('tag', 'step-2'), rotation: -8"));
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: AdaptiveTag());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task PixelsFittingOnlyOneFormatAreSentBack()
    {
        var tall = (await AdaptivePlan.SolveAsync(AdaptiveTag(), Target, Path.GetTempPath())).Geometry["tag"];
        var (from, to) = (tall["step-1"], tall["step-2"]);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var pixels = $"x: {(to.X - from.X).ToString(inv)}, y: {(to.Y - from.Y).ToString(inv)}, scale: {(to.W / from.W).ToString(inv)}, transformOrigin: '0 0'";
        var chat = new FakeChatClient(TagReply(pixels), TagReply("...ctx.to('tag', 'step-2'), transformOrigin: '0 0'"));
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: AdaptiveTag());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("[1x1]", fix);
        Assert.Contains("#tag", fix);
        Assert.Contains("layout.box", fix);
        Assert.DoesNotContain("[9x16]", fix);
    }

    [Fact]
    public async Task LoopStopsWhenReviewPasses()
    {
        var chat = new FakeChatClient(Reply(), Review(5));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.Single(result.Rounds);
        Assert.Equal(2, chat.Calls.Count);
    }

}
