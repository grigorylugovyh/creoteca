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
}
