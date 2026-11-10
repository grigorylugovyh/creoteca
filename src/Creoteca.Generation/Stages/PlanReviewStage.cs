using System.Globalization;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Render.Capture;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Stages;

public sealed record PlanReview(int Score, string Comment, List<ArtFix> Fixes);

public sealed class PlanReviewStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "PlanReview";
    public const int PassScore = 4;

    public Task<StageResult<PlanReview>> RunAsync(byte[] sheet, string plan, RenderTarget target, string sourceRunId, string model)
    {
        var prompt = prompts.Latest("plan-review", "default");
        return runner.RunAsync(new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["format"] = target.Format,
                ["duration"] = target.Duration.ToString(CultureInfo.InvariantCulture),
                ["times"] = string.Join(", ", PlanWireframe.Times(target).Select(t => t.ToString("0.0", CultureInfo.InvariantCulture))),
                ["plan"] = plan,
                ["frame"] = $"{target.Width}×{target.Height}",
                ["safe"] = DirectionStage.SafeZone(target),
                ["minFont"] = Math.Round(40.0 * target.Width / 1080).ToString(CultureInfo.InvariantCulture),
                ["minOffer"] = Math.Round(44.0 * target.Width / 1080).ToString(CultureInfo.InvariantCulture),
            },
            model,
            new { sourceRun = sourceRunId, plan },
            prompts.Latest("shared", "fix"),
            Temperature: 0.3,
            Schema: Schemas.Load(prompt.SchemaOr("plan-review")),
            MaxOutputTokens: 16000,
            Images: [new DataContent(sheet, "image/png")]), reply =>
        {
            var parsed = JsonReply.Parse<PlanReview>(reply);
            if (parsed.Error is not null)
                return new StageCheck<PlanReview>(null, [parsed.Error]);
            return new(parsed.Value, parsed.Value!.Score is < 1 or > 5 ? [$"/score: must be from 1 to 5, got {parsed.Value.Score}"] : []);
        });
    }
}
