using System.Text.Json;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;

namespace Creoteca.Generation.Tests;

public class PipelineTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));

    const string IngestReply = """
        { "pageType": "landing", "brandName": "Зелёный дом", "language": "ru", "valueProposition": "Растения, которые не нужно спасать",
          "offers": [], "benefits": ["Гарантия 30 дней"], "audience": [], "tone": "дружелюбный",
          "prices": [{ "label": "Доставка", "value": 490, "currency": "RUB", "oldValue": null }], "product": null, "contacts": [],
          "palette": { "background": "#0F2A1F", "text": "#F4F7F2", "accent": "#7BD389" } }
        """;

    const string AssetReply = """
        { "assets": [{ "id": "image-1", "description": "Логотип: зелёный лист", "verdict": "keep", "reason": null, "risk": null }] }
        """;

    const string BriefReply = """
        { "productName": "Растения", "category": "растения", "valueProposition": "Растения, которые не нужно спасать", "offer": "Доставка 490 ₽",
          "audience": [], "pains": [], "benefits": ["Гарантия 30 дней"], "proofs": [], "tone": "дружелюбный", "cta": "Подобрать растение",
          "mustInclude": [], "avoid": [] }
        """;

    const string ConceptsReply = """
        { "concepts": [
          { "id": "concept-1", "title": "А", "approach": "а", "hook": "а", "structure": "а", "whyItWorks": "а" },
          { "id": "concept-2", "title": "Б", "approach": "б", "hook": "б", "structure": "б", "whyItWorks": "б" },
          { "id": "concept-3", "title": "В", "approach": "в", "hook": "в", "structure": "в", "whyItWorks": "в" } ] }
        """;

    const string ScriptReply = """
        { "conceptId": "concept-2", "steps": [
          { "id": "step-1", "goal": "hook", "screenText": "Растения, которые не нужно спасать", "visualIdea": "Фикус", "assets": [], "illustration": "Фикус", "duration": 5, "emotion": "интерес" },
          { "id": "step-2", "goal": "offer", "screenText": "Доставка 490 ₽", "visualIdea": "Цена", "assets": [], "illustration": null, "duration": 5, "emotion": "выгода" },
          { "id": "step-3", "goal": "cta", "screenText": "Подобрать растение", "visualIdea": "Логотип", "assets": ["image-1"], "illustration": null, "duration": 5, "emotion": "решимость" } ] }
        """;

    const string PlanReply = """
        { "fonts": "modern", "freeformNotes": [], "scenes": [
          { "id": "s1", "scriptStepId": "step-1", "block": "illustration",
            "slots": { "illustration": { "id": "s1-art", "asset": "illustration-step-1" }, "caption": { "id": "s1-caption", "text": "Растения, которые не нужно спасать" } },
            "duration": { "base": 5, "min": 3, "max": 10 }, "transitionIn": { "type": "cut" } },
          { "id": "s2", "scriptStepId": "step-2", "block": "number-highlight",
            "slots": { "value": { "id": "s2-value", "text": "490 ₽" }, "label": { "id": "s2-label", "text": "доставка" } },
            "duration": { "base": 5, "min": 3, "max": 10 }, "transitionIn": { "type": "crossfade" } },
          { "id": "s3", "scriptStepId": "step-3", "block": "logo-cta",
            "slots": { "logo": { "id": "s3-logo", "asset": "image-1" }, "cta": { "id": "s3-cta", "text": "Подобрать растение" } },
            "duration": { "base": 5, "min": 3, "max": 10 }, "transitionIn": { "type": "cut" } } ] }
        """;

    const string ReviewReply = """
        { "recognition": { "score": 3, "comment": "общий хук" }, "painOffer": { "score": 3, "comment": "оффер общий" },
          "easySolution": { "score": 2, "comment": "не показана простота" }, "callToAction": { "score": 4, "comment": "понятно" },
          "improvements": ["Назвать симптом в первом кадре"] }
        """;

    const string SvgReply = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 400\"><circle cx=\"200\" cy=\"200\" r=\"120\" fill=\"#7BD389\"/></svg>";

    static SiteSnapshot Snapshot() => new(
        "https://green.example.com/", "https://green.example.com/", DateTimeOffset.Parse("2026-11-01T10:00:00Z"),
        PageExtractor.Extract(File.ReadAllText(Repo.Path("fixtures/sites/sample-landing/page.html")), new Uri("https://green.example.com/")),
        new PageColors("#0F2A1F", "#F4F7F2", null, ["#7BD389"]),
        [new SiteAsset("image-1", "svg", "logo", "assets/leaf-logo.svg", "Зелёный дом", null, null, null)])
    {
        Directory = Repo.Path("fixtures/scenes"),
    };

    static readonly Dictionary<string, string> StageModels = new()
    {
        ["AssetReview"] = "anthropic/claude-haiku-5.5",
        ["Ingest"] = "deepseek/deepseek-v4.1-flash",
        ["Brief"] = "anthropic/claude-haiku-5.5",
        ["Concepts"] = "anthropic/claude-sonnet-5.5",
        ["Script"] = "anthropic/claude-sonnet-5.5",
        ["ScenePlan"] = "anthropic/claude-sonnet-5.5",
        ["Illustration"] = "anthropic/claude-sonnet-5.5",
        ["Review"] = "anthropic/claude-haiku-5.5",
    };

    [Fact]
    public async Task RunsAllStagesInOrderAndWritesSummary()
    {
        var chat = new FakeChatClient(AssetReply, IngestReply, BriefReply, ConceptsReply, ScriptReply, ReviewReply, PlanReply, SvgReply);
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        var pipeline = new Pipeline(new StageRunner(new LlmClient(chat, Catalog), runs), new PromptRegistry(Repo.Path("prompts")), StageModels);
        var request = new PipelineRequest(2, new Targets(["vk"], ["1x1"], [15]), new Dictionary<string, string> { ["Script"] = "openai/gpt-6.1-sol" });

        var result = await pipeline.RunAsync(Snapshot(), request);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(["AssetReview", "Ingest", "Brief", "Concepts", "Script", "Review", "ScenePlan", "Illustration"], result.Stages.Select(s => s.Stage));
        Assert.Equal("openai/gpt-6.1-sol", result.Stages.Single(s => s.Stage == "Script").Model);
        Assert.Equal("openai/gpt-6.1-sol", chat.Calls[4].Options!.ModelId);
        Assert.Contains("\"Б\"", chat.Calls[4].Messages[0].Text);
        Assert.Equal(result.Stages.Sum(s => s.Cost), result.TotalCost);
        Assert.Equal(3, SceneDocument.Parse(File.ReadAllText(Path.Combine(result.ProjectDirectory!, "document.json"))).Scenes.Count);
        Assert.Contains("<circle", File.ReadAllText(Path.Combine(result.ProjectDirectory!, "assets", "illustrations", "step-1.svg")));

        var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(runs.Root, result.Stages.Single(s => s.Stage == "ScenePlan").RunId, "pipeline.json"))).RootElement;
        Assert.Equal(8, summary.GetProperty("stages").GetArrayLength());
    }

    [Fact]
    public async Task StopsAtFirstFailedStage()
    {
        var chat = new FakeChatClient(AssetReply, IngestReply, "нет", "нет", "нет");
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        var pipeline = new Pipeline(new StageRunner(new LlmClient(chat, Catalog), runs), new PromptRegistry(Repo.Path("prompts")), StageModels);

        var result = await pipeline.RunAsync(Snapshot(), new PipelineRequest(1, new Targets(["vk"], ["1x1"], [15]), new Dictionary<string, string>()));

        Assert.False(result.Success);
        Assert.Equal(["AssetReview", "Ingest", "Brief"], result.Stages.Select(s => s.Stage));
        Assert.False(result.Stages[^1].Success);
        Assert.NotEmpty(result.Errors);
    }
}
