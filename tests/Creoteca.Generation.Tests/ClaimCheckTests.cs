using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class ClaimCheckTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    const string Judge = "anthropic/claude-sonnet-5.5";
    const string Source = "Без вашего участия в процессах. Гарантия 30 дней на каждое растение.";

    static ClaimCheck Create(FakeChatClient chat) =>
        new(new StageRunner(new LlmClient(chat, Catalog), new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"))), Prompts);

    static VideoScript Steps(params string[] texts) =>
        new("claims", [.. texts.Select((t, i) => new ScriptStep($"step-{i + 1}", "claim", t, "", [], null, 0, ""))]);

    [Fact]
    public async Task ReplyWithoutClaimsIsSentBackNotACrash()
    {
        var chat = new FakeChatClient("""{ "verdict": "ok" }""", """{ "claims": [{ "stepId": "step-1", "supported": true, "reason": "" }] }""");

        var failures = await Create(chat).FailuresAsync(Steps("Бесплатно оценим, сколько вам должны"), "", Source, Judge);

        Assert.Empty(failures);
        Assert.Contains("step-1", chat.Calls[1].Messages.Last().Text);
    }

    [Fact]
    public async Task PhrasesFoundOnTheSiteWordForWordSkipTheJudge()
    {
        var chat = new FakeChatClient("""{ "claims": [{ "stepId": "step-2", "supported": false, "reason": "на сайте нет оценки суммы" }] }""");

        var failures = await Create(chat).FailuresAsync(Steps("без вашего участия в процессах", "Бесплатно оценим, сколько вам должны"), "", Source, Judge);

        var prompt = chat.Calls.Single().Messages[0].Text!;
        Assert.DoesNotContain("- step-1", prompt);
        Assert.Contains("- step-2: Бесплатно оценим", prompt);
        Assert.Equal(1, Assert.Single(failures).Index);
    }

    [Fact]
    public async Task NoCallWhenEveryPhraseIsOnTheSite()
    {
        var chat = new FakeChatClient();

        var failures = await Create(chat).FailuresAsync(Steps("Гарантия 30 дней"), "", Source, Judge);

        Assert.Empty(failures);
        Assert.Empty(chat.Calls);
    }
}
