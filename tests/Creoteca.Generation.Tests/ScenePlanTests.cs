using System.Text.Json.Nodes;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Tests;

public class ScenePlanTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    const string Model = "anthropic/claude-sonnet-5.5";

    static readonly SiteFacts Facts = new(
        "https://green.example.com/", "landing", "Зелёный дом", "ru", "Растения, которые не нужно спасать",
        [], ["Гарантия 30 дней"], [], "дружелюбный", [new SitePrice("Доставка", 490, "RUB", null)], null,
        ["Подобрать растение"], [], new SitePalette("#0F2A1F", "#F4F7F2", "#7BD389"), "image-1",
        [
            new SiteAsset("image-1", "svg", "logo", "assets/leaf-logo.svg", "Зелёный дом", null, null, null),
            new SiteAsset("image-2", "image", "content", "assets/photo-greenhouse.jpg", "Оранжерея", 1600, 1200, null),
            new SiteAsset("image-3", "image", "content", "assets/gallery-1.jpg", "Осень", 1600, 1200, null),
            new SiteAsset("video-1", "video", "content", "assets/clip-greenhouse.webm", null, 1280, 720, 4),
        ],
        Repo.Path("fixtures/scenes"));

    static readonly Brief Brief = new("Растения", "растения", "Растения, которые не нужно спасать", "Доставка 490 ₽", [], [], ["Гарантия 30 дней"], [], "дружелюбный", "Подобрать растение", [], []);

    static readonly VideoScript Script = new("concept-1",
    [
        new("step-1", "hook", "Растения, которые не нужно спасать", "Крупный текст", [], "Поникший фикус", 4, "сочувствие"),
        new("step-2", "proof", "Наша оранжерея", "Видео оранжереи", ["video-1"], null, 4, "доверие"),
        new("step-3", "cta", "Подобрать растение", "Логотип и кнопка", ["image-1"], null, 4, "решимость"),
    ]);

    static readonly Targets Targets = new(["vk"], ["1x1", "9x16"], [15]);

    static string Plan(string ctaText = "Подобрать растение", string extraScene = "", string notes = "[]") => $$"""
        {
          "fonts": "soft",
          "scenes": [
            {
              "id": "scene-hook", "scriptStepId": "step-1", "block": "illustration",
              "slots": {
                "illustration": { "id": "hook-art", "asset": "illustration-step-1" },
                "caption": { "id": "hook-caption", "text": "Растения, которые не нужно спасать" }
              },
              "duration": { "base": 4, "min": 3, "max": 8 },
              "transitionIn": { "type": "cut" }
            },
            {
              "id": "scene-proof", "scriptStepId": "step-2", "block": "video-clip",
              "slots": {
                "video": { "id": "proof-video", "asset": "video-1" },
                "caption": { "id": "proof-caption", "text": "Наша оранжерея" }
              },
              "duration": { "base": 4, "min": 3, "max": 8 },
              "transitionIn": { "type": "crossfade" }
            },{{extraScene}}
            {
              "id": "scene-cta", "scriptStepId": "step-3", "block": "logo-cta",
              "slots": {
                "logo": { "id": "cta-logo", "asset": "image-1" },
                "cta": { "id": "cta-button", "text": "{{ctaText}}" }
              },
              "duration": { "base": 4, "min": 3, "max": 8 },
              "transitionIn": { "type": "cut" }
            }
          ],
          "freeformNotes": {{notes}}
        }
        """;

    const string OverflowScene = """

            {
              "id": "scene-list", "scriptStepId": "step-2", "block": "icon-list",
              "slots": {
                "items": { "id": "list", "items": [
                  { "id": "li-1", "text": "Подробный пункт о преимуществах сервиса" },
                  { "id": "li-2", "text": "Подробный пункт о преимуществах сервиса" },
                  { "id": "li-3", "text": "Подробный пункт о преимуществах сервиса" },
                  { "id": "li-4", "text": "Подробный пункт о преимуществах сервиса" },
                  { "id": "li-5", "text": "Подробный пункт о преимуществах сервиса" }
                ] }
              },
              "duration": { "base": 10, "min": 1, "max": 12 },
              "transitionIn": { "type": "cut" }
            },
        """;

    static (ScenePlanStage Stage, RunStore Runs) Create(FakeChatClient chat)
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        return (new ScenePlanStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts), runs);
    }

    [Fact]
    public void BlockGuideDescribesEveryBlockWithLimits()
    {
        var guide = BlockGuide.Describe();

        foreach (var block in BlockCatalog.Blocks.Keys)
            Assert.Contains($"### {block}", guide);
        Assert.Contains("cta", guide);
        Assert.Contains("до 20 символов", guide);
        Assert.Contains("2–5 пунктов", guide);
        Assert.Contains("colorSweep", guide);
        Assert.Contains("premium", guide);
    }

    [Fact]
    public async Task AssemblesValidDocumentWithBrandAssetsAndTargets()
    {
        var chat = new FakeChatClient(Plan(notes: """[{ "scriptStepId": "step-1", "goal": "hook", "visualIdea": "Поникший фикус", "reason": "нет блока для персонажа" }]"""));
        var (stage, runs) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var plan = result.Value!;
        var doc = SceneDocument.Parse(plan.DocumentJson);
        Assert.Equal("#7BD389", doc.Brand.Palette.Accent);
        Assert.Equal("soft", doc.Brand.Fonts);
        Assert.Equal("image-1", doc.Brand.Logo);
        Assert.Equal(Targets.Formats, doc.Targets.Formats);
        Assert.Equal(["illustration-step-1", "image-1", "video-1"], doc.Assets.Select(a => a.Id).Order());
        Assert.Equal(4, doc.Assets.Single(a => a.Id == "video-1").Video!.Duration);
        Assert.Empty(SceneValidator.Validate(plan.DocumentJson));
        Assert.True(File.Exists(Path.Combine(plan.ProjectDirectory, "document.json")));
        Assert.True(File.Exists(Path.Combine(plan.ProjectDirectory, "assets", "clip-greenhouse.webm")));
        Assert.True(File.Exists(Path.Combine(plan.ProjectDirectory, "assets", "illustrations", "step-1.svg")));
        Assert.Equal("нет блока для персонажа", Assert.Single(plan.FreeformNotes).Reason);
        Assert.True(File.Exists(Path.Combine(runs.Root, result.RunId, "freeform.json")));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("### number-highlight", prompt);
        Assert.Contains("illustration-step-1", prompt);
        Assert.Contains("Наша оранжерея", prompt);
        Assert.IsType<Microsoft.Extensions.AI.ChatResponseFormatJson>(chat.Calls[0].Options!.ResponseFormat);
    }

    [Fact]
    public async Task ValidationErrorsGoBackWithDocumentPaths()
    {
        var chat = new FakeChatClient(Plan(ctaText: "Подобрать растение прямо сейчас"), Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model);

        Assert.True(result.Success);
        Assert.Contains("/scenes/2/slots/cta/text", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task SafeZoneViolationsGoBack()
    {
        var chat = new FakeChatClient(Plan(extraScene: OverflowScene), Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("safeZone.violation", fix);
        Assert.Contains("/scenes/2/slots/items/items/4", fix);
    }

    [Fact]
    public async Task SceneMustBeLongEnoughToRead()
    {
        const string duration = "\"base\": 4, \"min\": 3, \"max\": 8";
        var plan = Plan();
        var last = plan.LastIndexOf(duration, StringComparison.Ordinal);
        var chat = new FakeChatClient(plan[..last] + "\"base\": 0.8, \"min\": 0.5, \"max\": 8" + plan[(last + duration.Length)..], Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model);

        Assert.True(result.Success);
        Assert.Contains("/scenes/2/duration/base", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task WideImageInFullFrameBlockIsSentBack()
    {
        var facts = Facts with { Assets = [.. Facts.Assets, new SiteAsset("image-wide", "image", "content", "assets/photo-greenhouse.jpg", "Размеры", 1200, 537, null)] };
        const string scene = """

                {
                  "id": "scene-wide", "scriptStepId": "step-2", "block": "image-caption",
                  "slots": { "image": { "id": "wide-image", "asset": "image-wide" }, "caption": { "id": "wide-caption", "text": "Размеры" } },
                  "duration": { "base": 2, "min": 1.5, "max": 4 },
                  "transitionIn": { "type": "cut" }
                },
            """;
        var chat = new FakeChatClient(Plan(extraScene: scene), Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(facts, Brief, Script, Targets, "run-script", Model);

        Assert.True(result.Success);
        Assert.Contains("/scenes/2/slots/image/asset", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task MalformedNodesAreReportedNotThrown()
    {
        const string duration = "\"duration\": { \"base\": 4, \"min\": 3, \"max\": 8 }";
        var plan = Plan()
            .Replace("\"cta\": { \"id\": \"cta-button\", \"text\": \"Подобрать растение\" }", "\"cta\": \"Подобрать растение\"")
            .Replace("\"video\": { \"id\": \"proof-video\", \"asset\": \"video-1\" }", "\"video\": \"video-1\"");
        var first = plan.IndexOf(duration, StringComparison.Ordinal);
        var malformed = plan[..first] + "\"duration\": 4" + plan[(first + duration.Length)..];
        Assert.Contains("\"video\": \"video-1\"", malformed);
        var chat = new FakeChatClient(malformed, Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/scenes/2/slots/cta", chat.Calls[1].Messages[2].Text);
    }

    static readonly VideoScript SellingScript = Script with { FirstFrame = new("Растения, которые не нужно спасать", "Поникший фикус", "Растения погибают") };

    [Fact]
    public async Task FirstSceneShowsTheFirstFrameText()
    {
        var chat = new FakeChatClient(Plan().Replace("\"hook-caption\", \"text\": \"Растения, которые не нужно спасать\"", "\"hook-caption\", \"text\": \"Зелёный дом\""), Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, SellingScript, Targets, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/scenes/0", chat.Calls[1].Messages[2].Text);
        Assert.Contains("Растения, которые не нужно спасать", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task FirstSceneShowsThePainVisual()
    {
        var chat = new FakeChatClient(Plan().Replace("\"asset\": \"illustration-step-1\"", "\"asset\": \"image-3\""), Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, SellingScript, Targets, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("illustration-step-1", chat.Calls[1].Messages[2].Text);
    }

    [Theory]
    [InlineData("Зелёный дом!")]
    [InlineData("Растения под ключ")]
    public async Task FinalHeadlineDoesNotRepeatTheBrandName(string headline)
    {
        var withHeadline = Plan().Replace("\"logo\": { \"id\": \"cta-logo\", \"asset\": \"image-1\" },", $"\"logo\": {{ \"id\": \"cta-logo\", \"asset\": \"image-1\" }}, \"headline\": {{ \"id\": \"cta-headline\", \"text\": \"{headline}\" }},");
        Assert.Contains(headline, withHeadline);
        var chat = new FakeChatClient(withHeadline, Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief with { Product = new("Растения под ключ", "Подбор и уход") }, Script, Targets, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/scenes/2/slots/headline", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task FirstSceneIsTheHookStep()
    {
        var chat = new FakeChatClient(Plan().Replace("\"scriptStepId\": \"step-1\"", "\"scriptStepId\": \"step-2\""), Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, SellingScript, Targets, "run-script", Model);

        Assert.True(result.Success);
        Assert.Contains("/scenes/0/scriptStepId", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task UnknownScriptStepIsAnError()
    {
        var chat = new FakeChatClient(Plan().Replace("\"step-3\"", "\"step-9\""), Plan());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model);

        Assert.True(result.Success);
        Assert.Contains("/scenes/2/scriptStepId", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task IllustrationIsSanitizedAndSavedIntoProject()
    {
        var chat = new FakeChatClient(
            Plan(),
            "Вот иллюстрация:\n```svg\n<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\"><script>alert(1)</script><circle cx=\"50\" cy=\"50\" r=\"40\" fill=\"#7BD389\" onload=\"x()\"/></svg>\n```");
        var (stage, runs) = Create(chat);
        var plan = (await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model)).Value!;

        var result = await new IllustrationStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts)
            .RunAsync(plan, Script.Steps[0], Facts.Colors, "run-sceneplan", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var svg = File.ReadAllText(Path.Combine(plan.ProjectDirectory, "assets", "illustrations", "step-1.svg"));
        Assert.Contains("<circle", svg);
        Assert.DoesNotContain("script", svg);
        Assert.DoesNotContain("onload", svg);
        Assert.Contains("element script", result.Value!.Removed);
        Assert.Contains("Поникший фикус", chat.Calls[1].Messages[0].Text);
    }

    [Fact]
    public async Task InvalidIllustrationIsSentBack()
    {
        var chat = new FakeChatClient(Plan(), "Не могу нарисовать", "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><rect width=\"10\" height=\"10\"/></svg>");
        var (stage, runs) = Create(chat);
        var plan = (await stage.RunAsync(Facts, Brief, Script, Targets, "run-script", Model)).Value!;

        var result = await new IllustrationStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts)
            .RunAsync(plan, Script.Steps[0], Facts.Colors, "run-sceneplan", Model);

        Assert.True(result.Success);
        Assert.Contains("SVG", chat.Calls[2].Messages[2].Text);
    }
}
