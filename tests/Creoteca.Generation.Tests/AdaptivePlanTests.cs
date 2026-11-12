using System.Text.Json.Nodes;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Generation.Tests;

public class AdaptivePlanTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    static readonly PlatformProfiles Profiles = PlatformProfiles.Load(Repo.Path("platforms"));
    static readonly Creoteca.Render.Capture.RenderTarget Square = RenderTargets.Resolve(new Targets(["yandex-direct"], ["1x1"], [15]), Profiles).Targets.Single();
    static readonly Creoteca.Render.Capture.RenderTarget Tall = RenderTargets.Resolve(new Targets(["yandex-direct"], ["9x16"], [15]), Profiles).Targets.Single();

    static readonly SiteFacts Facts = new(
        "https://green.example.com/", "landing", "Зелёный дом", "ru", "Растения, которые не нужно спасать",
        [], ["Гарантия 30 дней"], [], "дружелюбный", [new SitePrice("Доставка", 490, "RUB", null)], null,
        ["Подобрать растение"], [], new SitePalette("#0F2A1F", "#F4F7F2", "#7BD389"), null, [], "");

    static readonly Brief Brief = new(Product: new("Зелёный дом", "Растения с доставкой"), MainOffer: new("Доставка 490 ₽", 490, "RUB"), CallToAction: new("подобрать растение", "Подобрать растение"));

    static readonly VideoScript Script = new("concept-1",
    [
        new("step-1", "hook", "Листья желтеют?", "Жёлтый лист", [], null, 3, "тревога"),
        new("step-2", "offer", "Доставка 490 ₽", "Цена", [], null, 6, "облегчение"),
        new("step-3", "cta", "Подобрать растение", "Бренд и кнопка", [], null, 4, "решимость"),
    ]);

    const string Css = """
        .safe { display: flex; flex-direction: column; gap: 3cqh; padding: 3cqw; }
        .step-2 .safe, .step-3 .safe { justify-content: center; }
        [data-slot="hook-title"] { font-size: 8cqw; }
        [data-slot="leaf"] { width: 30cqw; aspect-ratio: 1; }
        [data-slot="price"] { font-size: 7cqw; }
        [data-slot="price-line"] { width: 30cqw; height: 0.6cqw; }
        [data-slot="cta"] { font-size: 6cqw; }
        """;

    static JsonObject Adaptive(string css = Css) => JsonNode.Parse($$"""
        {
          "metaphor": "Жёлтый лист снова становится зелёным",
          "motif": "лист",
          "mood": "спокойная забота",
          "palette": { "background": "#F4F7F2", "text": "#0F2A1F", "accent": "#3E8E5A", "extra": [] },
          "fonts": { "heading": "Manrope", "body": "Inter" },
          "motion": "мягкие вплывания",
          "signature": "лист зеленеет у цены",
          "devices": [ { "id": "carry", "purpose": "лист связывает боль и решение", "step": "step-1" } ],
          "rhythm": "тихо — цена — финал",
          "structure": "one-scene",
          "storyboard": [
            { "stepId": "step-1", "frame": "лист и вопрос", "transition": "лист зеленеет", "start": 0, "end": 4, "transitionType": "carry" },
            { "stepId": "step-2", "frame": "цена", "transition": "растворение", "start": 4, "end": 10, "transitionType": "crossfade" },
            { "stepId": "step-3", "frame": "призыв", "transition": "финал", "start": 10, "end": 15, "transitionType": "hold" }
          ],
          "layout": {{System.Text.Json.JsonSerializer.Serialize(css)}},
          "elements": [
            { "id": "bg", "what": "фон палитры", "text": null, "role": null, "font": null, "maxLines": null, "layer": 0, "bleed": true, "attachTo": null, "purpose": "фон", "highlights": null, "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [], "exit": null, "gaps": null },
            { "id": "hook-title", "what": "заголовок", "text": "Листья желтеют?", "role": "headline", "font": "heading", "maxLines": 2, "layer": 3, "bleed": false, "attachTo": null, "purpose": "ситуация", "highlights": null, "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [], "exit": { "at": 3.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "leaf", "what": "жёлтый лист", "text": null, "role": null, "font": null, "maxLines": null, "layer": 1, "bleed": false, "attachTo": null, "purpose": "проблема", "highlights": null, "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [ { "at": 3, "what": "зеленеет" } ], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "price", "what": "цена", "text": "Доставка 490 ₽", "role": "offer", "font": "heading", "maxLines": 1, "layer": 3, "bleed": false, "attachTo": null, "purpose": "оффер", "highlights": null, "enter": { "at": 4.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "price-line", "what": "линия под ценой", "text": null, "role": null, "font": null, "maxLines": null, "layer": 2, "bleed": false, "attachTo": null, "purpose": "подчёркивает цену", "highlights": "price", "enter": { "at": 5, "how": "прорисовывается", "duration": 0.5 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "cta", "what": "призыв", "text": "Подобрать растение", "role": "cta", "font": "body", "maxLines": 1, "layer": 3, "bleed": false, "attachTo": null, "purpose": "призыв", "highlights": null, "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null, "gaps": null }
          ]
        }
        """)!.AsObject();

    static Task<(StageResult<CreativeDirection> Result, FakeChatClient Chat)> Run(params string[] replies) => Reviewed(null, replies);

    static async Task<(StageResult<CreativeDirection> Result, FakeChatClient Chat)> Reviewed(string? reviewModel, params string[] replies)
    {
        var chat = new FakeChatClient(replies);
        Runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        var stage = new DirectionStage(new StageRunner(new LlmClient(chat, Catalog), Runs), Prompts);
        return (await stage.RunAsync(Facts with { Url = "" }, Brief, Script, "1x1", "run-script", Model, target: Square, reviewModel: reviewModel), chat);
    }

    static RunStore Runs = null!;

    static string Review(string comment) => $$"""{ "score": 3, "comment": "{{comment}}", "fixes": [{ "target": "#price", "problem": "мелко", "fix": "крупнее" }] }""";

    [Fact]
    public async Task EachFormatGetsAWireframeAndAReview()
    {
        var (result, chat) = await Reviewed(Model, Adaptive().ToJsonString(), Review("квадрат"), Review("вертикаль"));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(3, chat.Calls.Count);
        var run = Path.Combine(Runs.Root, result.RunId);
        Assert.True(File.Exists(Path.Combine(run, "wireframe-1x1.png")));
        Assert.True(File.Exists(Path.Combine(run, "wireframe-9x16.png")));
        Assert.Contains(result.Warnings!, w => w.StartsWith("[1x1] wireframe review 3/5: квадрат"));
        Assert.Contains(result.Warnings!, w => w.StartsWith("[9x16] wireframe review 3/5: вертикаль"));
    }

    [Fact]
    public async Task AdaptivePlanIsLaidOutAndCheckedForEachFormat()
    {
        var (result, chat) = await Run(Adaptive().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains("cqw", result.Value!.Layout);
        Assert.Null(result.Value.Elements![1].Box);

        var tall = (await AdaptivePlan.SolveAsync(result.Value, Tall, Path.GetTempPath())).Placed;
        var title = tall.Elements!.Single(e => e.Id == "hook-title");
        Assert.True(title.Box!.Y >= 0 && title.Box.Y + title.Box.H <= 1440);
        Assert.Equal(8 * 10.8, title.FontSize!.Value, 1);
        Assert.Equal(new(0, 0, 1080, 1920), tall.Elements!.Single(e => e.Id == "bg").Box);
        var leaf = tall.Elements!.Single(e => e.Id == "leaf");
        Assert.Contains(leaf.Changes!, c => c.At == 4 && c.Box is not null);
    }

    [Fact]
    public async Task ElementWithoutSizeInAStepIsSentBack()
    {
        var sizeless = Css.Replace("[data-slot=\"leaf\"] { width: 30cqw; aspect-ratio: 1; }", ".step-1 [data-slot=\"leaf\"] { width: 30cqw; aspect-ratio: 1; }");

        var (result, chat) = await Run(Adaptive(sizeless).ToJsonString(), Adaptive().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("#leaf", fix);
        Assert.Contains("step-2", fix);
        Assert.Contains("no size", fix);
    }

    [Fact]
    public void ElementLeavingAsTheNextStepStartsBelongsOnlyToItsOwnStep()
    {
        var beats = new List<StoryboardFrame> { new("step-1", "", "", Start: 0, End: 4), new("step-2", "", "", Start: 4, End: 10) };
        var leaving = new PlanElement("hook", "заголовок", "ситуация", null, new(0, "стоит", 0), new(3.9, "растворяется", 0.5));

        Assert.Equal(["step-1"], AdaptivePlan.Steps(leaving, beats, 15));
    }

    [Fact]
    public async Task StepThatFillsLittleOfTheFrameIsANote()
    {
        var (result, chat) = await Run(Adaptive().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains(result.Warnings!, w => w.StartsWith("[9x16] step-3 fills") && w.Contains("% of the safe zone"));
    }

    [Fact]
    public async Task PixelsInTheLayoutAreSentBack()
    {
        var (result, chat) = await Run(Adaptive(Css + "\n[data-slot=\"cta\"] { font-size: 64px; }").ToJsonString(), Adaptive().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/layout", fix);
        Assert.Contains("64px", fix);
    }

    [Fact]
    public async Task TextThatDoesNotFitInOneFormatIsSentBackWithThatFormat()
    {
        var squeezed = Css + "\n@container frame (aspect-ratio < 0.9) { [data-slot=\"price\"] { width: 20cqw; } }";

        var (result, chat) = await Run(Adaptive(squeezed).ToJsonString(), Adaptive().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("9x16", fix);
        Assert.Contains("#price", fix);
    }
}
