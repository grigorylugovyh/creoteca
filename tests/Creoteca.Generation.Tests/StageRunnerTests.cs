using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class StageRunnerTests
{
    sealed record Answer(string Title, int Count);

    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));

    static readonly PromptTemplate Prompt = new("brief", "default", 1, "json", "test", "Опиши {{subject}}");

    static readonly PromptTemplate Fix = new PromptRegistry(Repo.Path("prompts")).Latest("shared", "fix");

    static string RunsRoot() => Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}");

    static StageCheck<Answer> Check(string text)
    {
        var parsed = JsonReply.Parse<Answer>(text);
        if (parsed.Error is not null)
            return new(default, [parsed.Error]);
        return parsed.Value!.Count > 0 ? new(parsed.Value, []) : new(parsed.Value, ["/count: must be positive"]);
    }

    static StageCall Call() => new("Brief", Prompt, new Dictionary<string, string> { ["subject"] = "сайт" }, "anthropic/claude-sonnet-5.5", new { url = "https://example.com" }, Fix);

    [Fact]
    public async Task ValidFirstAnswerMakesOneAttempt()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":3}""");
        var runs = new RunStore(RunsRoot());

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call(), Check);

        Assert.True(result.Success);
        Assert.Equal(new Answer("Бриф", 3), result.Value);
        Assert.Single(chat.Calls);
        Assert.Equal("anthropic/claude-sonnet-5.5", chat.Calls[0].Options!.ModelId);
        Assert.Equal("Опиши сайт", chat.Calls[0].Messages.Single().Text);
        var record = runs.Load(result.RunId);
        Assert.Equal("succeeded", record.Status);
        Assert.Equal(("Brief", "default", 1, "anthropic/claude-sonnet-5.5"), (record.Stage, record.PromptName, record.PromptVersion, record.Model));
        var attempt = Assert.Single(record.Attempts);
        Assert.Equal((1000, 200), (attempt.InputTokens, attempt.OutputTokens));
        Assert.Equal(0.004m, attempt.Cost);
        Assert.Equal("computed", attempt.CostSource);
        Assert.Equal(0.004m, record.TotalCost);
    }

    [Fact]
    public async Task CallWithoutItsOwnLimitGetsTheDefaultLimitAndAnEmptyCutReplyIsAskedAgain()
    {
        var chat = new FakeChatClient("", """{"title":"Бриф","count":3}""");
        chat.Truncated.Add(0);
        var runs = new RunStore(RunsRoot());

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call(), Check);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(StageRunner.DefaultMaxOutputTokens, chat.Calls[0].Options!.MaxOutputTokens);
        Assert.Equal(2, chat.Calls.Count);
        Assert.Single(chat.Calls[1].Messages);
        Assert.Equal(2, runs.Load(result.RunId).Attempts.Count);
    }

    [Fact]
    public async Task CutReplyStopsTheStageWithoutFixAttempts()
    {
        var chat = new FakeChatClient("""{"title":"Бр""", """{"title":"Бриф","count":3}""");
        chat.Truncated.Add(0);
        var runs = new RunStore(RunsRoot());
        var checks = 0;

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call() with { MaxOutputTokens = 64000 }, text => { checks++; return Check(text); });

        Assert.False(result.Success);
        Assert.Single(chat.Calls);
        Assert.Equal(0, checks);
        var error = Assert.Single(result.Errors);
        Assert.Contains("обрезан на 200 токенах ответа, лимит 64000", error);
        var record = runs.Load(result.RunId);
        Assert.Equal("failed", record.Status);
        Assert.Equal(error, Assert.Single(record.Attempts).ParseError);
    }

    [Fact]
    public async Task ImagesGoWithThePrompt()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":3}""");
        var image = new Microsoft.Extensions.AI.DataContent(new byte[] { 1, 2, 3 }, "image/png");

        await new StageRunner(new LlmClient(chat, Catalog), new RunStore(RunsRoot())).RunAsync(Call() with { Images = [image] }, Check);

        var message = chat.Calls[0].Messages.Single();
        Assert.Equal("Опиши сайт", message.Text);
        Assert.Contains(message.Contents, c => c is Microsoft.Extensions.AI.DataContent { MediaType: "image/png" });
    }

    [Fact]
    public async Task FollowUpContinuesTheConversation()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":3}""");
        var followUp = new List<Microsoft.Extensions.AI.ChatMessage>
        {
            new(Microsoft.Extensions.AI.ChatRole.Assistant, "прошлый ответ"),
            new(Microsoft.Extensions.AI.ChatRole.User, "исправь по замечаниям"),
        };
        var runs = new RunStore(RunsRoot());

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call() with { FollowUp = followUp }, Check);

        Assert.Equal(["Опиши сайт", "прошлый ответ", "исправь по замечаниям"], chat.Calls[0].Messages.Select(m => m.Text));
        Assert.Equal("исправь по замечаниям", File.ReadAllText(Path.Combine(runs.Root, result.RunId, "attempt-1.prompt.md")));
    }

    [Fact]
    public async Task ReasoningEffortAndOutputLimitReachTheModel()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":3}""");

        await new StageRunner(new LlmClient(chat, Catalog), new RunStore(RunsRoot())).RunAsync(Call() with { ReasoningEffort = "low", MaxOutputTokens = 24000 }, Check);

        var options = chat.Calls[0].Options!;
        Assert.Equal(24000, options.MaxOutputTokens);
        var raw = Assert.IsType<OpenAI.Chat.ChatCompletionOptions>(options.RawRepresentationFactory!(chat));
        Assert.Equal(OpenAI.Chat.ChatReasoningEffortLevel.Low, raw.ReasoningEffortLevel);
    }

    [Fact]
    public async Task ParseErrorIsRecordedAndFixed()
    {
        var chat = new FakeChatClient("это не JSON", "```json\n{\"title\":\"Бриф\",\"count\":1}\n```");
        var runs = new RunStore(RunsRoot());

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call(), Check);

        Assert.True(result.Success);
        Assert.Equal(2, chat.Calls.Count);
        var second = chat.Calls[1].Messages;
        Assert.Equal(3, second.Count);
        Assert.Equal("это не JSON", second[1].Text);
        Assert.Contains("JSON", second[2].Text);
        var record = runs.Load(result.RunId);
        Assert.False(record.Attempts[0].ParseOk);
        Assert.NotNull(record.Attempts[0].ParseError);
        Assert.True(record.Attempts[1].ParseOk);
        Assert.Equal(0.008m, record.TotalCost);
    }

    [Fact]
    public async Task ValidationErrorsAreSentBack()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":0}""", """{"title":"Бриф","count":2}""");
        var runs = new RunStore(RunsRoot());

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call(), Check);

        Assert.True(result.Success);
        Assert.Contains("/count: must be positive", chat.Calls[1].Messages[2].Text);
        var record = runs.Load(result.RunId);
        Assert.True(record.Attempts[0].ParseOk);
        Assert.Equal(["/count: must be positive"], record.Attempts[0].Errors);
    }

    static StageCheck<Answer> Soft(string text)
    {
        var parsed = JsonReply.Parse<Answer>(text);
        return new(parsed.Value, [], parsed.Value!.Count > 1 ? [] : ["/count: one is thin"]);
    }

    [Fact]
    public async Task WarningsGetFixAttemptsAndShipWhenTheyRunOut()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":1}""", """{"title":"Бриф","count":1}""");
        var runs = new RunStore(RunsRoot());

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call() with { MaxFixAttempts = 1 }, Soft);

        Assert.True(result.Success);
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains("/count: one is thin", chat.Calls[1].Messages[2].Text);
        Assert.Equal(["/count: one is thin"], result.Warnings);
    }

    [Fact]
    public async Task StopsAfterTwoFixAttempts()
    {
        var chat = new FakeChatClient("нет", "нет", "нет", "нет");
        var runs = new RunStore(RunsRoot());

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call(), Check);

        Assert.False(result.Success);
        Assert.Equal(3, chat.Calls.Count);
        Assert.Equal("failed", runs.Load(result.RunId).Status);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public async Task RunFolderKeepsFullInputAndResponses()
    {
        var chat = new FakeChatClient("нет", """{"title":"Бриф","count":2}""");
        var root = RunsRoot();
        var runs = new RunStore(root);

        var result = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call(), Check);

        var dir = Path.Combine(root, result.RunId);
        Assert.Contains("example.com", File.ReadAllText(Path.Combine(dir, "input.json")));
        Assert.Equal("Опиши сайт", File.ReadAllText(Path.Combine(dir, "attempt-1.prompt.md")));
        Assert.Equal("нет", File.ReadAllText(Path.Combine(dir, "attempt-1.response.txt")));
        Assert.Contains("Бриф", File.ReadAllText(Path.Combine(dir, "output.json")));
        Assert.Equal(1, JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "run.json"))).RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Single(runs.List());
    }

    [Fact]
    public async Task ThrowingCheckClosesRunAsFailed()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":2}""");
        var runs = new RunStore(RunsRoot());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync<Answer>(Call(), _ => throw new InvalidOperationException("сломалась проверка")));

        var record = Assert.Single(runs.List());
        Assert.Equal("failed", record.Status);
        Assert.Equal(0.004m, record.TotalCost);
    }

    [Fact]
    public async Task EditedOutputBecomesNewRunWithSameInput()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":2}""");
        var runs = new RunStore(RunsRoot());
        var original = await new StageRunner(new LlmClient(chat, Catalog), runs).RunAsync(Call(), Check);

        var edited = runs.SaveEdited(original.RunId, new Answer("Правка", 5));

        var record = runs.Load(edited);
        Assert.Equal("edited", record.Status);
        Assert.Equal("Brief", record.Stage);
        Assert.Equal(original.RunId, record.EditedFrom);
        Assert.Equal(0, record.TotalCost);
        Assert.Equal(new Answer("Правка", 5), runs.LoadOutput<Answer>(edited));
        Assert.Equal("https://example.com", runs.LoadInput<string>(edited, "url"));
    }

    [Fact]
    public async Task SchemaIsPassedAsResponseFormat()
    {
        var chat = new FakeChatClient("""{"title":"Бриф","count":2}""");
        var schema = JsonDocument.Parse("""{"type":"object","properties":{"title":{"type":"string"}}}""").RootElement;

        await new StageRunner(new LlmClient(chat, Catalog), new RunStore(RunsRoot())).RunAsync(Call() with { Schema = schema }, Check);

        Assert.IsType<Microsoft.Extensions.AI.ChatResponseFormatJson>(chat.Calls[0].Options!.ResponseFormat);
    }
}
