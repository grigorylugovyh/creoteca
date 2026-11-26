using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Xunit;

namespace Creoteca.Generation.Tests;

public class PlanReviewStageTests
{
    [Fact]
    public async Task ReviewReasonsLowSoItsAnswerIsNotCutOff()
    {
        var chat = new FakeChatClient("""{"score":4,"comment":"ok","fixes":[]}""");
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        var catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
        var target = RenderTargets.Resolve(new Targets(["vk"], ["1x1"], [30]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

        await new PlanReviewStage(new StageRunner(new LlmClient(chat, catalog), runs), new PromptRegistry(Repo.Path("prompts")))
            .RunAsync([1, 2, 3], "план", target, "run-plan", "anthropic/claude-haiku-5.5", times: [0.5]);

        var raw = Assert.IsType<OpenAI.Chat.ChatCompletionOptions>(chat.Calls[0].Options!.RawRepresentationFactory!(chat));
        Assert.Equal(OpenAI.Chat.ChatReasoningEffortLevel.Low, raw.ReasoningEffortLevel);
    }
}
