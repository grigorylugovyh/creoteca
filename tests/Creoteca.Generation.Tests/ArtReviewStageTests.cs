using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Tests;

public class ArtReviewStageTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    static readonly Creoteca.Render.Capture.RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["9x16"], [15]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

    const string Review = """
        {
          "harmony": { "score": 4, "comment": "Палитра цельная" },
          "flow": { "score": 3, "comment": "Переход к цене резкий" },
          "devices": { "score": 4, "comment": "Счётчик усиливает цену" },
          "composition": { "score": 4, "comment": "Одна доминанта в кадре" },
          "readability": { "score": 5, "comment": "Текст крупный" },
          "density": { "score": 2, "comment": "Кадры пустые" },
          "distinctness": { "score": 4, "comment": "Шаги разные" },
          "tone": { "score": 5, "comment": "Спокойный ритм под тему" },
          "signature": { "status": "weak", "comment": "Контур подменён подчёркиванием" },
          "fixes": [{ "target": "#price", "problem": "цена появляется скачком", "fix": "вводи цену из-под маски за 0.6 с" }]
        }
        """;

    static readonly VideoScript Script = new("concept-1",
    [
        new("step-1", "hook", "Листья желтеют?", "Жёлтый лист", [], null, 3, "тревога"),
        new("step-2", "offer", "от 490 ₽", "Цена", [], null, 6, "облегчение"),
    ]);

    static Composition Sample() => new("9x16", 15,
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.html")),
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.css")),
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.js")));

    static (ArtReviewStage Stage, RunStore Runs) Create(FakeChatClient chat)
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        return (new ArtReviewStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts), runs);
    }

    [Fact]
    public async Task HookIsScoredApartFromTheAverage()
    {
        var chat = new FakeChatClient(Review.Replace("\"fixes\":", "\"hook\": { \"score\": 2, \"comment\": \"Без звука непонятно, что продают\" }, \"fixes\":"));
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Sample(), Repo.Path("fixtures/scenes"), Target, Script, null, "run-composition", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, result.Value!.Hook!.Score);
        Assert.Equal(28.0 / 7, result.Value.Overall, 3);
        Assert.Contains("hook", chat.Calls[0].Messages.Single().Text);
    }

    [Fact]
    public async Task ReviewsContactSheetOfComposition()
    {
        var chat = new FakeChatClient(Review);
        var (stage, runs) = Create(chat);

        var result = await stage.RunAsync(Sample(), Repo.Path("fixtures/scenes"), Target, Script, null, "run-composition", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(28.0 / 7, result.Value!.Overall, 3);
        Assert.Equal("weak", result.Value.Signature!.Status);
        Assert.Equal("#price", Assert.Single(result.Value.Fixes).Target);
        Assert.Equal(ArtReviewStage.MaxOutputTokens, chat.Calls[0].Options!.MaxOutputTokens);
        var message = chat.Calls[0].Messages.Single();
        Assert.Contains(message.Contents, c => c is DataContent { MediaType: "image/png" });
        Assert.Contains("14.5", message.Text);
        Assert.Contains("13.2", message.Text);
        Assert.Contains("back.out(2)", message.Text);
        Assert.Contains("#cta", message.Text);
        Assert.NotEmpty(result.Value.Sheet!);
        Assert.True(File.Exists(Path.Combine(runs.Root, result.RunId, "sheet.png")));
    }

    [Fact]
    public void DensityAndDistinctnessWeighHalfAndToneCountsFully()
    {
        var review = new ArtReview(new(4, ""), new(4, ""), new(4, ""), new(4, ""), new(4, ""), [], Density: new(2, ""), Distinctness: new(2, ""), Tone: new(5, ""));

        Assert.Equal((4 * 5 + 5 + 0.5 * 2 + 0.5 * 2) / 7.0, review.Overall, 3);
    }

    [Fact]
    public async Task UnknownSignatureStatusIsSentBack()
    {
        var chat = new FakeChatClient(Review.Replace("\"status\": \"weak\"", "\"status\": \"great\""), Review);
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Sample(), Repo.Path("fixtures/scenes"), Target, Script, null, "run-composition", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/signature/status", chat.Calls[1].Messages.Last().Text);
    }

    [Fact]
    public void OverallSkipsCriteriaMissingFromOlderReviews()
    {
        var review = new ArtReview(new(4, ""), new(2, ""), new(4, ""), new(4, ""), new(5, ""), []);

        Assert.Equal(3.8, review.Overall, 3);
    }

    [Fact]
    public async Task ScoresMustBeOneToFive()
    {
        var chat = new FakeChatClient(Review.Replace("\"score\": 5", "\"score\": 9"), Review);
        var (stage, _) = Create(chat);

        await stage.RunAsync(Sample(), Repo.Path("fixtures/scenes"), Target, Script, null, "run-composition", Model);

        Assert.Contains("/readability/score", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task LowScoreNeedsFixes()
    {
        var low = Review.Replace("\"score\": 4", "\"score\": 2").Replace("\"score\": 5", "\"score\": 2");
        var noFixes = low[..low.IndexOf("\"fixes\"", StringComparison.Ordinal)] + "\"fixes\": [] }";
        var chat = new FakeChatClient(noFixes, Review);
        var (stage, _) = Create(chat);

        await stage.RunAsync(Sample(), Repo.Path("fixtures/scenes"), Target, Script, null, "run-composition", Model);

        Assert.Contains("/fixes", chat.Calls[1].Messages[2].Text);
    }
}
