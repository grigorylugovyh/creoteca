using System.Text.Json;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Render.Model;

namespace Creoteca.Generation.Stages;

public sealed record PipelineRequest(int Concept, Targets Targets, IReadOnlyDictionary<string, string> ModelOverrides, string? Materials = null);

public sealed record StageSummary(string Stage, string RunId, string Model, bool Success, decimal Cost, long LatencyMs, int Attempts);

public sealed record PipelineResult(bool Success, List<StageSummary> Stages, decimal TotalCost, string? ProjectDirectory, IReadOnlyList<string> Errors);

public sealed class Pipeline(StageRunner runner, PromptRegistry prompts, IReadOnlyDictionary<string, string> stageModels)
{
    public async Task<PipelineResult> RunAsync(SiteSnapshot snapshot, PipelineRequest request, Action<StageSummary>? progress = null)
    {
        var stages = new List<StageSummary>();
        string Model(string stage) => request.ModelOverrides.GetValueOrDefault(stage) ?? stageModels[stage];

        bool Record<T>(string stage, StageResult<T> result)
        {
            var summary = result.RunId.Length == 0
                ? new StageSummary(stage, "", Model(stage), false, 0, 0, 0)
                : Summarize(stage, result.RunId, Model(stage), result.Success);
            stages.Add(summary);
            progress?.Invoke(summary);
            return result.Success;
        }

        PipelineResult Fail(IReadOnlyList<string> errors) => new(false, stages, stages.Sum(s => s.Cost), null, errors);

        var assets = await new AssetReviewStage(runner, prompts).RunAsync(snapshot, Model(AssetReviewStage.StageName));
        if (!Record(AssetReviewStage.StageName, assets))
            return Fail(assets.Errors);

        var ingest = await new IngestStage(runner, prompts).RunAsync(assets.Value!, Model(IngestStage.StageName), materials: request.Materials);
        if (!Record(IngestStage.StageName, ingest))
            return Fail(ingest.Errors);
        var facts = ingest.Value!;

        var brief = await new BriefStage(runner, prompts).RunAsync(facts, ingest.RunId, Model(BriefStage.StageName), judgeModel: stageModels.GetValueOrDefault(ClaimCheck.StageName));
        if (!Record(BriefStage.StageName, brief))
            return Fail(brief.Errors);

        var concepts = await new ConceptsStage(runner, prompts).RunAsync(facts, brief.Value!, brief.RunId, Model(ConceptsStage.StageName), judgeModel: stageModels.GetValueOrDefault(ClaimCheck.StageName));
        if (!Record(ConceptsStage.StageName, concepts))
            return Fail(concepts.Errors);
        var concept = concepts.Value!.Concepts[Math.Clamp(request.Concept, 1, concepts.Value.Concepts.Count) - 1];

        var script = await new ScriptStage(runner, prompts).RunAsync(facts, brief.Value!, concept, request.Targets.Durations.Min(), concepts.RunId, Model(ScriptStage.StageName), judgeModel: stageModels.GetValueOrDefault(ClaimCheck.StageName));
        if (!Record(ScriptStage.StageName, script))
            return Fail(script.Errors);

        var review = await new ReviewStage(runner, prompts).RunAsync(brief.Value!, script.Value!, script.RunId, Model(ReviewStage.StageName));
        Record(ReviewStage.StageName, review);

        var plan = await new ScenePlanStage(runner, prompts).RunAsync(facts, brief.Value!, script.Value!, request.Targets, script.RunId, Model(ScenePlanStage.StageName));
        if (!Record(ScenePlanStage.StageName, plan))
            return Fail(plan.Errors);

        var used = SceneDocument.Parse(plan.Value!.DocumentJson).Assets.Select(a => a.Id).ToHashSet();
        var errors = new List<string>();
        foreach (var step in script.Value!.Steps.Where(s => s.Illustration is not null && used.Contains($"illustration-{s.Id}")))
        {
            var illustration = await new IllustrationStage(runner, prompts).RunAsync(plan.Value, step, facts.Colors, plan.RunId, Model(IllustrationStage.StageName));
            if (!Record(IllustrationStage.StageName, illustration))
                errors.AddRange(illustration.Errors.Select(e => $"{step.Id}: {e}"));
        }

        var result = new PipelineResult(errors.Count == 0, stages, stages.Sum(s => s.Cost), plan.Value.ProjectDirectory, errors);
        File.WriteAllText(
            Path.Combine(runner.Runs.Root, plan.RunId, "pipeline.json"),
            JsonSerializer.Serialize(
                new { snapshot = snapshot.Directory, request, result.Success, result.TotalCost, result.ProjectDirectory, result.Stages, result.Errors },
                new JsonSerializerOptions(PromptJson.Options) { WriteIndented = true }));
        return result;
    }

    StageSummary Summarize(string stage, string runId, string model, bool success)
    {
        var record = runner.Runs.Load(runId);
        return new StageSummary(stage, runId, model, success, record.TotalCost, record.Attempts.Sum(a => a.LatencyMs), record.Attempts.Count);
    }
}
