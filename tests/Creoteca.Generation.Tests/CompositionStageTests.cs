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
    public async Task LinterErrorsGoBackWithElementIds()
    {
        var chat = new FakeChatClient(Reply(css: ".cta { font-size: 24px; }"), Reply());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("#cta: text.small", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task FirstFrameMustShowTheHook()
    {
        var chat = new FakeChatClient(Reply(), Reply(), Reply());
        var (stage, _) = Create(chat);
        var script = Script with { FirstFrame = new("Растения погибают?", "Жёлтый лист", "Растения болеют") };

        await stage.RunAsync(Facts, Brief, script, Target, "run-script", Model);

        Assert.Contains("Растения погибают?", chat.Calls[1].Messages[2].Text);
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
    public async Task EveryScriptTextMustBeShown()
    {
        var script = Script with { Steps = [Script.Steps[0], Script.Steps[1] with { ScreenText = "Гарантия 30 дней на растения" }, Script.Steps[2]] };
        var chat = new FakeChatClient(Reply(), Reply(), Reply());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief, script, Target, "run-script", Model);

        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("step-2", fix);
        Assert.Contains("Гарантия 30 дней на растения", fix);
        Assert.DoesNotContain("step-1", fix);
    }

    [Fact]
    public async Task CallToActionIsRequiredOnlyWhenBriefSaysSo()
    {
        var hidden = Reply(css: ".cta { display: none; }");
        var optional = new FakeChatClient(hidden);
        var required = new FakeChatClient(hidden, Reply());

        var script = Script with { Steps = [Script.Steps[0], Script.Steps[1], Script.Steps[2] with { ScreenText = "Зелёный дом" }] };

        var free = await Create(optional).Stage.RunAsync(Facts, Brief, script, Target, "run-script", Model);
        await Create(required).Stage.RunAsync(Facts, Brief with { CallToAction = Brief.CallToAction! with { Required = true } }, script, Target, "run-script", Model);

        Assert.True(free.Success, string.Join("; ", free.Errors));
        Assert.Single(optional.Calls);
        Assert.Contains("call to action \"Подобрать растение\"", required.Calls[1].Messages[2].Text);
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

    static CreativeDirection Direction(string heading = "Unbounded") => new(
        "Жёлтый лист снова зеленеет", "лист", "спокойная забота",
        new("#0F2A1F", "#F4F7F2", "#7BD389"), new(heading, "Manrope"),
        "мягкие вплывания", "лист превращается в цену",
        [new("carry", "лист связывает боль и решение", "step-1"), new("counter", "цена как аргумент", "step-2")],
        [new("step-1", "вопрос и лист", "лист уезжает", TransitionType: "carry"), new("step-2", "цена", "заливка", TransitionType: "color-dip"), new("step-3", "бренд", "финал", TransitionType: "hold")]);

    [Fact]
    public async Task MainSubjectsAreCheckedAgainstPlannedScale()
    {
        var direction = Direction() with
        {
            Rhythm = "тихо — цена — финал",
            Storyboard =
            [
                new("step-1", "вопрос", "уход", 0, 3.5, "вопрос", "фон", [], "carry", "large"),
                new("step-2", "фото и цена", "заливка", 3.5, 10, "фото оранжереи", "фон", [], "color-dip", "full"),
                new("step-3", "бренд", "финал", 10, 15, "бренд", "фон", [], "hold", "large"),
            ],
        };
        var marked = Reply().Replace("data-id=\"hook\"", "data-id=\"hook\" data-subject=\"step-1\"")
            .Replace("data-id=\"photo\"", "data-id=\"photo\" data-subject=\"step-2\"")
            .Replace("data-id=\"brand\"", "data-id=\"brand\" data-subject=\"step-3\"");
        var chat = new FakeChatClient(Reply(), marked);
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: direction);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("data-subject", chat.Calls[0].Messages[0].Text);
        Assert.Contains("subject.missing", chat.Calls[1].Messages.Last().Text);
    }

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

    [Fact]
    public async Task ReviseSendsPreviousCodeAndCritique()
    {
        var chat = new FakeChatClient(Reply());
        var (stage, _) = Create(chat);
        var previous = new Composition("9x16", 15, Part("html"), Part("css"), Part("js"));
        var review = new ArtReview(new(4, "ок"), new(2, "резко"), new(4, "ок"), new(4, "ок"), new(5, "ок"), [new("#price", "цена появляется скачком", "вводи цену из-под маски")])
        {
            Notes = ["from 2 s to 4 s the frame has fewer than 5 visible elements"],
            Sheet = [1, 2, 3],
        };

        var result = await stage.ReviseAsync(previous, review, Facts, Brief, Script, Target, "run-review", Model, Direction());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var messages = chat.Calls[0].Messages;
        Assert.Equal(3, messages.Count);
        Assert.Contains("```html", messages[1].Text);
        Assert.Contains("вводи цену из-под маски", messages[2].Text);
        Assert.Contains("fewer than 5 visible elements", messages[2].Text);
        Assert.Contains(messages[2].Contents, c => c is DataContent { MediaType: "image/png" });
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
    public async Task LoopRevisesTwiceAndKeepsTheBestRound()
    {
        var chat = new FakeChatClient(Reply(), Review(2), Reply(), Review(4), Reply(), Review(3));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.Equal(3, result.Rounds.Count);
        Assert.Equal(4, result.Review!.Overall);
        Assert.Equal(result.Rounds[1].RunId, result.Best.RunId);
        Assert.Contains("цена мелкая 2", chat.Calls[2].Messages[2].Text);
        Assert.Contains("цена мелкая 4", chat.Calls[4].Messages[2].Text);
        var revise = Assert.IsType<OpenAI.Chat.ChatCompletionOptions>(chat.Calls[2].Options!.RawRepresentationFactory!(chat));
        Assert.Equal(OpenAI.Chat.ChatReasoningEffortLevel.Medium, revise.ReasoningEffortLevel);
        Assert.Equal(chat.Calls.Sum(_ => 0.004m), result.Cost);
    }

    [Fact]
    public async Task LoopWritesOneFreshDraftWhenFixesRunOut()
    {
        var broken = Reply(css: ".cta { font-size: 24px; }");
        var chat = new FakeChatClient(broken, broken, broken, Reply(), Review(5));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.True(result.Best.Success, string.Join("; ", result.Best.Errors));
        Assert.Single(result.Rounds);
        Assert.Equal(5, chat.Calls.Count);
        Assert.Single(chat.Calls[3].Messages);
    }

    [Fact]
    public async Task LoopStopsWhenARevisionDoesNotImprove()
    {
        var chat = new FakeChatClient(Reply(), Review(3), Reply(), Review(3));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.Equal(2, result.Rounds.Count);
        Assert.Equal(4, chat.Calls.Count);
        Assert.Equal(result.Rounds[0].RunId, result.Best.RunId);
    }

    [Fact]
    public async Task LoopStopsWhenReviewPasses()
    {
        var chat = new FakeChatClient(Reply(), Review(5));

        var result = await Loop(chat).RunAsync(Facts, Brief, Script, Target, "run-direction", Model, Model, Direction());

        Assert.Single(result.Rounds);
        Assert.Equal(2, chat.Calls.Count);
    }

    [Fact]
    public async Task CompositionUsesDirectionFonts()
    {
        var chat = new FakeChatClient(Reply(), Reply(), Reply());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief, Script, Target, "run-direction", Model, direction: Direction("Oswald"));

        Assert.Contains("Oswald", chat.Calls[1].Messages[2].Text);
    }
}
