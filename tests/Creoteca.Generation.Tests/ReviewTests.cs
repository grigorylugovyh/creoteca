using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class ReviewTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    const string Model = "anthropic/claude-haiku-5.5";

    const string Review = """
        {
          "recognition": { "score": 5, "comment": "Первый кадр называет симптом, который видит аватар" },
          "painOffer": { "score": 4, "comment": "Гарантия закрывает страх снова потерять растение" },
          "easySolution": { "score": 3, "comment": "Не показано, сколько шагов до результата" },
          "callToAction": { "score": 4, "comment": "Кнопка понятна" },
          "improvements": ["Показать путь в два шага: заявка и доставка"]
        }
        """;

    static Brief Brief => JsonReply.Parse<Brief>(CreativeStagesTests.BriefV2).Value!;

    static VideoScript Script => JsonReply.Parse<VideoScript>(CreativeStagesTests.ScriptV3).Value!;

    static ReviewStage Stage(FakeChatClient chat) =>
        new(new StageRunner(new LlmClient(chat, Catalog), new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"))), Prompts);

    [Fact]
    public async Task ScoresScriptAgainstSellingCriteria()
    {
        var chat = new FakeChatClient(Review);

        var result = await Stage(chat).RunAsync(Brief, Script, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(4.0, result.Value!.Overall);
        Assert.Equal(5, result.Value.Recognition.Score);
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Листья желтеют?", prompt);
        Assert.Contains("Растения желтеют и погибают", prompt);
        Assert.IsType<Microsoft.Extensions.AI.ChatResponseFormatJson>(chat.Calls[0].Options!.ResponseFormat);
    }

    [Fact]
    public async Task ScoresMustBeOneToFive()
    {
        var chat = new FakeChatClient(Review.Replace("\"score\": 5", "\"score\": 7"), Review);

        var result = await Stage(chat).RunAsync(Brief, Script, "run-script", Model);

        Assert.True(result.Success);
        Assert.Contains("/recognition/score", chat.Calls[1].Messages[2].Text);
    }
}
