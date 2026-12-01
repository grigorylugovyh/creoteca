using System.Text.Json.Nodes;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Xunit;

namespace Creoteca.Generation.Tests;

public class GraphicsStageTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    static readonly Creoteca.Render.Capture.RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["1x1"], [30]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();
    static readonly Dictionary<string, string> Assets = new() { ["image-19"] = "assets/photo-greenhouse.jpg", ["image-16"] = "assets/gallery-1.jpg" };

    static string Reply => File.ReadAllText(Repo.Path("fixtures/fake-llm/graphics.txt"));

    static string Changed(Action<JsonNode> change)
    {
        var reply = JsonNode.Parse(Reply)!;
        change(reply["graphics"]!);
        return reply.ToJsonString();
    }

    static SceneDirection Plan() => System.Text.Json.JsonSerializer.Deserialize<SceneDirection>(File.ReadAllText(Repo.Path("fixtures/scene-plans/leaf.json")), JsonReply.Options)!;

    static (GraphicsStage Stage, RunStore Runs) Create(FakeChatClient chat)
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        return (new GraphicsStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts), runs);
    }

    static Task<StageResult<SceneDirection>> Run(GraphicsStage stage) =>
        stage.RunAsync(Plan(), Target, Repo.Path("fixtures/scenes"), Assets, Model);

    [Fact]
    public async Task DrawsEveryGraphicOfThePlan()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, runs) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("data-part=\"blade\"", result.Value!.Graphics["leaf"].Svg);
        Assert.Equal("#5E9E5A", result.Value.Graphics["leaf"].Values!.Value.GetProperty("green").GetProperty("blade").GetProperty("fill").GetString());
        var prompt = chat.Calls[0].Messages[0].Text;
        Assert.Contains("### leaf (hero)", prompt);
        Assert.Contains("- green: лист сочно-зелёный, поднят", prompt);
        Assert.Contains("элемент hook-leaf", prompt);
        Assert.Contains("width: 40cqw; aspect-ratio: 4 / 5", prompt);
        Assert.Contains(GraphicsChecks.Rules[0].Text, prompt);
        var directory = Path.Combine(runs.Root, result.RunId);
        Assert.True(File.Exists(Path.Combine(directory, "graphics.json")));
        Assert.True(new FileInfo(Path.Combine(directory, GraphicsStage.StatesSheet)).Length > 1000);
    }

    [Fact]
    public async Task AMismatchOfTheValuesIsANote()
    {
        var chat = new FakeChatClient(Changed(g => g["leaf"]!["values"]!["green"]!["vein"]!.AsObject().Add("opacity", 2)), Reply);
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains(result.Warnings!, w => w.Contains("/graphics/leaf/values/green"));
    }

    [Fact]
    public async Task AMissingGraphicGoesBackToTheModel()
    {
        var chat = new FakeChatClient(Changed(g => g.AsObject().Remove("leaf")), Reply);
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains("/graphics/leaf", chat.Calls[1].Messages[^1].Text);
    }

    [Fact]
    public async Task CodeThatBreaksTheVideoGoesBackToTheModel()
    {
        var chat = new FakeChatClient(Changed(g => g["check"]!["code"] = "svg.querySelector('[data-part=\"nope\"]').style.opacity = 0;"), Reply);
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains("the graphic values or code break the video", chat.Calls[1].Messages[^1].Text);
    }
}
