using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record ReviewScore(int Score, string Comment);

public sealed record CreativeReview(ReviewScore Recognition, ReviewScore PainOffer, ReviewScore EasySolution, ReviewScore CallToAction, List<string> Improvements, double Overall = 0);

public sealed class ReviewStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Review";

    public async Task<StageResult<CreativeReview>> RunAsync(Brief brief, VideoScript script, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        prompt ??= prompts.Latest("review", "default");
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
            },
            model,
            new { sourceRun = sourceRunId, brief, script },
            prompts.Latest("shared", "fix"),
            Temperature: 0.2,
            Schema: Schemas.Load(prompt.SchemaOr("review")));
        return await runner.RunAsync(call, Check);
    }

    static StageCheck<CreativeReview> Check(string reply)
    {
        var parsed = JsonReply.Parse<CreativeReview>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var review = parsed.Value!;
        var errors = new List<string>();
        var scores = new[] { ("recognition", review.Recognition), ("painOffer", review.PainOffer), ("easySolution", review.EasySolution), ("callToAction", review.CallToAction) };
        foreach (var (name, score) in scores)
        {
            if (score is null)
                errors.Add($"/{name}: must be present");
            else if (score.Score is < 1 or > 5)
                errors.Add($"/{name}/score: must be 1..5, got {score.Score}");
            else if (string.IsNullOrWhiteSpace(score.Comment))
                errors.Add($"/{name}/comment: explain the score");
        }
        if (review.Improvements is not { Count: > 0 })
            errors.Add("/improvements: give at least one concrete improvement");
        var overall = errors.Count == 0 ? Math.Round(scores.Average(s => s.Item2.Score), 2) : 0;
        return new(review with { Overall = overall }, errors);
    }
}
