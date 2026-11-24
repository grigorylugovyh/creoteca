using System.Text.Json;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Labs;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class PromptLabTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));

    const string Brief = """
        { "productName": "Растения", "category": "растения", "valueProposition": "Растения, которые не нужно спасать", "offer": null,
          "audience": [], "pains": [], "benefits": ["Гарантия 30 дней"], "proofs": [], "tone": "дружелюбный", "cta": "Подобрать растение",
          "mustInclude": [], "avoid": [] }
        """;

    static readonly SiteFacts Facts = new(
        "https://green.example.com/", "landing", "Зелёный дом", "ru", "Растения, которые не нужно спасать",
        [], ["Гарантия 30 дней"], [], "дружелюбный", [], null, [], [], new SitePalette("#0F2A1F", "#F4F7F2", "#7BD389"), null, [], "");

    static (PromptLab Lab, RunStore Runs, FakeChatClient Chat, PromptRegistry Prompts, string IngestRun) Create(params string[] replies) =>
        Create(Facts, null, replies);

    static (PromptLab Lab, RunStore Runs, FakeChatClient Chat, PromptRegistry Prompts, string IngestRun) Create(SiteFacts facts, string? judgeModel, params string[] replies)
    {
        var root = Path.Combine(Path.GetTempPath(), $"creoteca-lab-{Guid.NewGuid():N}");
        var promptsRoot = Path.Combine(root, "prompts");
        foreach (var file in Directory.GetFiles(Repo.Path("prompts"), "*.md", SearchOption.AllDirectories))
        {
            var target = Path.Combine(promptsRoot, Path.GetRelativePath(Repo.Path("prompts"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        File.WriteAllText(Path.Combine(promptsRoot, "brief", "default.v2.md"), "---\nstage: brief\nformat: json\nchanges: короче\n---\nБриф по фактам: {{facts}}\n");

        var runs = new RunStore(Path.Combine(root, "runs"));
        var ingest = runs.Start("Ingest", "default", 1, "deepseek/deepseek-v4.1-flash", 0.2, new { });
        ingest.Complete(true, facts);

        var chat = new FakeChatClient(replies);
        var prompts = new PromptRegistry(promptsRoot);
        var lab = new PromptLab(new StageRunner(new LlmClient(chat, Catalog), runs), prompts, Path.Combine(root, "labs"), judgeModel);
        return (lab, runs, chat, prompts, ingest.Record.RunId);
    }

    [Fact]
    public async Task ClaimJudgeRunsOnItsOwnModel()
    {
        var (lab, _, chat, prompts, ingestRun) = Create(CreativeStagesTests.Facts, "z-ai/glm-5.3",
            CreativeStagesTests.LeadBriefJson, CreativeStagesTests.HookReadings, CreativeStagesTests.HookVerdicts(), CreativeStagesTests.BriefClaims());

        var session = await lab.RunAsync(new LabInput("Brief", ingestRun), [prompts.Latest("brief", "default")], ["deepseek/deepseek-v4.1-flash"]);

        Assert.True(session.Cells[0].Success, session.Cells[0].Error);
        Assert.Equal("deepseek/deepseek-v4.1-flash", chat.Calls[0].Options!.ModelId);
        Assert.Equal("z-ai/glm-5.3", chat.Calls[3].Options!.ModelId);
    }

    [Fact]
    public async Task RunsEveryPromptWithEveryModel()
    {
        var (lab, runs, chat, prompts, ingestRun) = Create(Brief, Brief, Brief, Brief);
        var templates = prompts.List("brief").Where(p => p.Version <= 2).ToList();
        string[] models = ["anthropic/claude-haiku-5.5", "deepseek/deepseek-v4.1-flash"];

        var session = await lab.RunAsync(new LabInput("Brief", ingestRun), templates, models);

        Assert.Equal(4, session.Cells.Count);
        Assert.All(session.Cells, c => Assert.True(c.Success, c.Error));
        Assert.Equal(["default.v1", "default.v1", "default.v2", "default.v2"], session.Cells.Select(c => c.Prompt));
        Assert.Equal(models.Concat(models), session.Cells.Select(c => c.Model));
        Assert.Equal(models.Concat(models), chat.Calls.Select(c => c.Options!.ModelId));
        Assert.StartsWith("Бриф по фактам", chat.Calls[2].Messages[0].Text);
        Assert.Equal(2, runs.Load(session.Cells[3].RunId!).PromptVersion);

        var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(lab.Root, $"{session.Id}.json"))).RootElement;
        Assert.Equal(4, saved.GetProperty("cells").GetArrayLength());
        Assert.Equal(session.Id, lab.Load(session.Id).Id);
    }

    [Fact]
    public async Task FailedCellDoesNotStopMatrix()
    {
        var (lab, _, _, prompts, ingestRun) = Create("нет", "нет", "нет", Brief);

        var session = await lab.RunAsync(new LabInput("Brief", ingestRun), [prompts.Get("brief", "default", 1)], ["anthropic/claude-haiku-5.5", "deepseek/deepseek-v4.1-flash"]);

        Assert.False(session.Cells[0].Success);
        Assert.True(session.Cells[1].Success);
    }

    [Fact]
    public async Task ReportsProgressAfterEachCell()
    {
        var (lab, _, _, prompts, ingestRun) = Create(Brief, Brief);
        var progress = new List<int>();

        await lab.RunAsync(new LabInput("Brief", ingestRun), [prompts.Get("brief", "default", 1)], ["anthropic/claude-haiku-5.5", "deepseek/deepseek-v4.1-flash"], s => progress.Add(s.Cells.Count(c => c.RunId is not null)));

        Assert.Equal([1, 2], progress);
    }

    [Fact]
    public void StageDirectoriesMatchPromptFolders()
    {
        foreach (var stage in PromptLab.Stages)
            Assert.NotEmpty(new PromptRegistry(Repo.Path("prompts")).List(PromptLab.PromptStage(stage)));
    }
}
