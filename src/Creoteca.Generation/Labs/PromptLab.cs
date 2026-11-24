using System.Text.Json;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Generation.Labs;

public sealed record LabInput(string Stage, string? SourceRunId = null, string? SnapshotDirectory = null, int Concept = 1, int Duration = 15, Targets? Targets = null);

public sealed record LabCell(string Prompt, string Model, string? RunId, bool Success, string? Error);

public sealed record LabSession(string Id, DateTimeOffset CreatedAt, LabInput Input, List<string> Prompts, List<string> Models, List<LabCell> Cells);

public sealed class PromptLab(StageRunner runner, PromptRegistry prompts, string root, string? judgeModel = null)
{
    public static readonly string[] Stages = ["Ingest", "Brief", "Concepts", "Script", "Review", "ScenePlan", "Illustration", "Direction", "Composition", "ArtReview"];

    static readonly JsonSerializerOptions Json = new(PromptJson.Options) { WriteIndented = true };

    public string Root { get; } = root;

    public static string PromptStage(string stage) => stage switch
    {
        "ScenePlan" => "scene-plan",
        "ArtReview" => "art-review",
        _ => stage.ToLowerInvariant(),
    };

    public static string? SourceStage(string stage) => stage switch
    {
        "Brief" => "Ingest",
        "Concepts" => "Brief",
        "Script" => "Concepts",
        "Review" => "Script",
        "ScenePlan" => "Script",
        "Illustration" => "ScenePlan",
        "Direction" => "Script",
        "Composition" => "Direction",
        "ArtReview" => "Composition",
        _ => null,
    };

    public async Task<LabSession> RunAsync(LabInput input, IReadOnlyList<PromptTemplate> templates, IReadOnlyList<string> models, Action<LabSession>? progress = null)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new LabSession(
            $"{now:yyyyMMdd-HHmmss}-lab-{Guid.NewGuid().ToString("N")[..6]}",
            now,
            input,
            templates.Select(t => $"{t.Name}.v{t.Version}").ToList(),
            [.. models],
            templates.SelectMany(t => models.Select(m => new LabCell($"{t.Name}.v{t.Version}", m, null, false, null))).ToList());
        Save(session);

        var index = 0;
        foreach (var template in templates)
        foreach (var model in models)
        {
            LabCell cell;
            try
            {
                var (runId, success, errors) = await RunCellAsync(input, template, model);
                cell = session.Cells[index] with { RunId = runId, Success = success, Error = success ? null : string.Join("; ", errors) };
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                cell = session.Cells[index] with { Error = e.Message };
            }
            session.Cells[index++] = cell;
            Save(session);
            progress?.Invoke(session);
        }
        return session;
    }

    public LabSession Load(string id) =>
        JsonSerializer.Deserialize<LabSession>(File.ReadAllText(Path.Combine(Root, $"{id}.json")), Json)!;

    public IReadOnlyList<LabSession> List() =>
        Directory.Exists(Root)
            ? Directory.GetFiles(Root, "*.json").Select(f => Load(Path.GetFileNameWithoutExtension(f))).OrderByDescending(s => s.CreatedAt).ToList()
            : [];

    void Save(LabSession session)
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, $"{session.Id}.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(session, Json));
        File.Move(path + ".tmp", path, true);
    }

    async Task<(string RunId, bool Success, IReadOnlyList<string> Errors)> RunCellAsync(LabInput input, PromptTemplate template, string model)
    {
        var runs = runner.Runs;
        var source = input.SourceRunId;
        switch (input.Stage)
        {
            case "Ingest":
            {
                var r = await new IngestStage(runner, prompts).RunAsync(SiteSnapshot.Load(input.SnapshotDirectory!), model, template);
                return (r.RunId, r.Success, r.Errors);
            }
            case "Brief":
            {
                var r = await new BriefStage(runner, prompts).RunAsync(runs.LoadOutput<SiteFacts>(source!), source!, model, template, judgeModel: judgeModel);
                return (r.RunId, r.Success, r.Errors);
            }
            case "Concepts":
            {
                var r = await new ConceptsStage(runner, prompts).RunAsync(runs.LoadInput<SiteFacts>(source!, "facts"), runs.LoadOutput<Brief>(source!), source!, model, template, judgeModel);
                return (r.RunId, r.Success, r.Errors);
            }
            case "Script":
            {
                var concepts = runs.LoadOutput<ConceptSet>(source!).Concepts;
                var r = await new ScriptStage(runner, prompts).RunAsync(
                    runs.LoadInput<SiteFacts>(source!, "facts"), runs.LoadInput<Brief>(source!, "brief"),
                    concepts[Math.Clamp(input.Concept, 1, concepts.Count) - 1], input.Duration, source!, model, template, judgeModel: judgeModel);
                return (r.RunId, r.Success, r.Errors);
            }
            case "Review":
            {
                var r = await new ReviewStage(runner, prompts).RunAsync(runs.LoadInput<Brief>(source!, "brief"), runs.LoadOutput<VideoScript>(source!), source!, model, template);
                return (r.RunId, r.Success, r.Errors);
            }
            case "ScenePlan":
            {
                var targets = input.Targets ?? new Targets(["yandex-direct", "vk"], ["1x1", "9x16"], [runs.LoadInput<int>(source!, "targetDuration")]);
                var r = await new ScenePlanStage(runner, prompts).RunAsync(
                    runs.LoadInput<SiteFacts>(source!, "facts"), runs.LoadInput<Brief>(source!, "brief"), runs.LoadOutput<VideoScript>(source!), targets, source!, model, template);
                return (r.RunId, r.Success, r.Errors);
            }
            case "Illustration":
            {
                var plan = runs.LoadOutput<ScenePlan>(source!);
                var script = runs.LoadInput<VideoScript>(source!, "script");
                var step = script.Steps.FirstOrDefault(s => s.Illustration is not null)
                    ?? throw new InvalidOperationException("The script has no steps with illustrations");
                var scratch = Path.Combine(Root, "scratch", Guid.NewGuid().ToString("N"));
                var r = await new IllustrationStage(runner, prompts).RunAsync(plan with { ProjectDirectory = scratch }, step, runs.LoadInput<SiteFacts>(source!, "facts").Colors, source!, model, template);
                return (r.RunId, r.Success, r.Errors);
            }
            case "Direction":
            {
                var format = input.Targets?.Formats[0] ?? "9x16";
                var r = await new DirectionStage(runner, prompts).RunAsync(
                    runs.LoadInput<SiteFacts>(source!, "facts"), runs.LoadInput<Brief>(source!, "brief"), runs.LoadOutput<VideoScript>(source!), format, source!, model, template, runs.LoadInput<int>(source!, "targetDuration"), judgeModel: judgeModel);
                return (r.RunId, r.Success, r.Errors);
            }
            case "Composition":
            {
                var fromDirection = runs.Load(source!).Stage == DirectionStage.StageName;
                var scriptRun = fromDirection ? runs.LoadInput<string>(source!, "sourceRun") : source!;
                var script = fromDirection ? runs.LoadInput<VideoScript>(source!, "script") : runs.LoadOutput<VideoScript>(source!);
                var direction = fromDirection ? runs.LoadOutput<CreativeDirection>(source!) : null;
                var format = fromDirection ? runs.LoadInput<string>(source!, "format") : "9x16";
                var target = RenderTargets.Resolve(new Targets([input.Targets?.Platforms[0] ?? "vk"], [format], [runs.LoadInput<int>(scriptRun, "targetDuration")]), PlatformProfiles.Default).Targets.Single();
                var r = await new CompositionStage(runner, prompts).RunAsync(
                    runs.LoadInput<SiteFacts>(source!, "facts"), runs.LoadInput<Brief>(source!, "brief"), script, target, source!, model, template, direction);
                return (r.RunId, r.Success, r.Errors);
            }
            case "ArtReview":
            {
                var project = Path.Combine(runs.Root, source!, "project");
                var composition = Composition.Parse(File.ReadAllText(Path.Combine(project, "composition.json")));
                var target = RenderTargets.Resolve(new Targets([input.Targets?.Platforms[0] ?? "vk"], [composition.Format], [composition.Duration]), PlatformProfiles.Default).Targets.Single();
                var r = await new ArtReviewStage(runner, prompts).RunAsync(
                    composition, project, target, runs.LoadInput<VideoScript>(source!, "script"), runs.LoadInput<CreativeDirection?>(source!, "direction"), source!, model, template);
                return (r.RunId, r.Success, r.Errors);
            }
            default:
                throw new InvalidOperationException($"Unknown stage {input.Stage}");
        }
    }
}
