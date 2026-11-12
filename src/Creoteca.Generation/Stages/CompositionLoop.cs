using Creoteca.Generation.Ingest;
using Creoteca.Render.Capture;

namespace Creoteca.Generation.Stages;

public sealed record LoopRound(string RunId, ArtReview? Review);

public sealed record LoopResult(StageResult<CompositionResult> Best, ArtReview? Review, IReadOnlyList<LoopRound> Rounds, decimal Cost);

public sealed class CompositionLoop(CompositionStage composer, ArtReviewStage reviewer)
{
    public async Task<LoopResult> RunAsync(SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, string sourceRunId, string composeModel, string reviewModel,
        CreativeDirection? direction, string? reasoningEffort = "low", Action<string>? log = null)
    {
        if (direction?.Layout is { Length: > 0 })
            direction = await AdaptivePlan.SolveAsync(direction, target, Path.GetTempPath());
        var built = await composer.RunAsync(facts, brief, script, target, sourceRunId, composeModel, direction: direction, reasoningEffort: reasoningEffort);
        if (!built.Success)
        {
            log?.Invoke($"composition {built.RunId} failed: {string.Join("; ", built.Errors)}");
            return new(built, null, [], built.Cost);
        }
        foreach (var warning in built.Warnings ?? [])
            log?.Invoke($"warning: {warning}");
        var review = await reviewer.RunAsync(built.Value!.Composition, built.Value.ProjectDirectory, target, script, direction, built.RunId, reviewModel);
        log?.Invoke($"composition {built.RunId}, review {review.RunId}: {(review.Value is null ? "failed" : review.Value.Overall.ToString("0.0"))}");
        return new(built, review.Value, [new(built.RunId, review.Value)], built.Cost + review.Cost);
    }
}
