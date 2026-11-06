using Creoteca.Generation.Ingest;
using Creoteca.Render.Capture;

namespace Creoteca.Generation.Stages;

public sealed record LoopRound(string RunId, ArtReview? Review);

public sealed record LoopResult(StageResult<CompositionResult> Best, ArtReview? Review, IReadOnlyList<LoopRound> Rounds, decimal Cost);

public sealed class CompositionLoop(CompositionStage composer, ArtReviewStage reviewer)
{
    public const int MaxRevisions = 2;

    public async Task<LoopResult> RunAsync(SiteFacts facts, Brief brief, VideoScript script, RenderTarget target, string sourceRunId, string composeModel, string reviewModel,
        CreativeDirection? direction, string? reasoningEffort = "low", string? reviseReasoningEffort = "medium", Action<string>? log = null)
    {
        var current = await composer.RunAsync(facts, brief, script, target, sourceRunId, composeModel, direction: direction, reasoningEffort: reasoningEffort);
        var cost = current.Cost;
        if (!current.Success)
        {
            log?.Invoke($"draft {current.RunId} failed, writing a fresh one: {string.Join("; ", current.Errors)}");
            current = await composer.RunAsync(facts, brief, script, target, sourceRunId, composeModel, direction: direction, reasoningEffort: reasoningEffort);
            cost += current.Cost;
        }
        var rounds = new List<LoopRound>();
        var best = current;
        ArtReview? bestReview = null;
        for (var revision = 0; current.Success; revision++)
        {
            var review = await reviewer.RunAsync(current.Value!.Composition, current.Value.ProjectDirectory, target, script, direction, current.RunId, reviewModel);
            cost += review.Cost;
            rounds.Add(new(current.RunId, review.Value));
            log?.Invoke($"round {rounds.Count}: composition {current.RunId}, review {review.RunId}: {(review.Value is null ? "failed" : review.Value.Overall.ToString("0.0"))}");
            var improved = bestReview is null || review.Value is not null && review.Value.Overall > bestReview.Overall;
            if (improved)
                (best, bestReview) = (current, review.Value);
            if (review.Value is not { } critique || critique.Overall >= ArtReviewStage.PassScore || revision == MaxRevisions)
                break;
            if (!improved)
            {
                log?.Invoke($"round {rounds.Count} did not improve on {bestReview!.Overall:0.0}, stopping");
                break;
            }

            var revised = await composer.ReviseAsync(current.Value.Composition, critique, facts, brief, script, target, review.RunId, composeModel, direction, reasoningEffort: reviseReasoningEffort);
            cost += revised.Cost;
            if (!revised.Success)
            {
                log?.Invoke($"revision {revised.RunId} failed: {string.Join("; ", revised.Errors)}");
                break;
            }
            current = revised;
        }
        return new(best, bestReview, rounds, cost);
    }
}
