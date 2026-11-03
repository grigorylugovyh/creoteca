using System.Globalization;
using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Stages;

public sealed record ArtScore(int Score, string Comment);

public sealed record ArtFix(string Target, string Problem, string Fix);

public sealed record ArtReview(ArtScore Harmony, ArtScore Flow, ArtScore Devices, ArtScore Composition, ArtScore Readability, List<ArtFix> Fixes)
{
    public double Overall => Scores.Average(s => s.Score);

    IEnumerable<ArtScore> Scores => [Harmony, Flow, Devices, Composition, Readability];
}

public sealed class ArtReviewStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "ArtReview";
    public const double PassScore = 4;
    public const int Frames = 8;
    public const int MaxFixes = 6;

    public async Task<StageResult<ArtReview>> RunAsync(Composition composition, string projectDirectory, RenderTarget target, VideoScript script, CreativeDirection? direction, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        prompt ??= prompts.Latest("art-review", "default");
        var times = Enumerable.Range(0, Frames).Select(i => Math.Round(i * (target.Duration - 0.5) / (Frames - 1), 1)).ToArray();
        byte[] sheet;
        await using (var session = await PlayerSession.OpenCompositionAsync(composition, projectDirectory, target))
            sheet = await session.ContactSheetAsync(times, columns: 4, cellWidth: target.Width >= target.Height ? 360 : 270);

        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["times"] = string.Join(", ", times.Select(t => t.ToString("0.0", CultureInfo.InvariantCulture))),
                ["format"] = target.Format,
                ["duration"] = target.Duration.ToString(CultureInfo.InvariantCulture),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
                ["direction"] = direction is null ? "нет" : JsonSerializer.Serialize(direction, PromptJson.Options),
            },
            model,
            new { sourceRun = sourceRunId, target, times, script, direction },
            prompts.Latest("shared", "fix"),
            Temperature: 0.3,
            Schema: Schemas.Load(prompt.SchemaOr("art-review")),
            Images: [new DataContent(sheet, "image/png")]);
        var saved = false;
        return await runner.RunAsync(call, (run, reply) =>
        {
            if (!saved)
                File.WriteAllBytes(Path.Combine(run.Directory, "sheet.png"), sheet);
            saved = true;
            return Task.FromResult(Check(reply));
        });
    }

    static StageCheck<ArtReview> Check(string reply)
    {
        var parsed = JsonReply.Parse<ArtReview>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var review = parsed.Value!;
        var errors = new List<string>();
        foreach (var (name, score) in new[] { ("harmony", review.Harmony), ("flow", review.Flow), ("devices", review.Devices), ("composition", review.Composition), ("readability", review.Readability) })
        {
            if (score is null)
                errors.Add($"/{name}: is required");
            else if (score.Score is < 1 or > 5)
                errors.Add($"/{name}/score: must be from 1 to 5, got {score.Score}");
        }
        if (errors.Count > 0)
            return new(null, errors);

        var fixes = review.Fixes ?? [];
        if (fixes.Count > MaxFixes)
            errors.Add($"/fixes: keep the {MaxFixes} most important fixes, got {fixes.Count}");
        if (review.Overall < PassScore && fixes.Count == 0)
            errors.Add($"/fixes: the average score is below {PassScore}, give concrete fixes");
        for (var i = 0; i < fixes.Count; i++)
            if (string.IsNullOrWhiteSpace(fixes[i].Target) || string.IsNullOrWhiteSpace(fixes[i].Problem) || string.IsNullOrWhiteSpace(fixes[i].Fix))
                errors.Add($"/fixes/{i}: target, problem and fix must not be empty");
        return new(review with { Fixes = fixes }, errors);
    }
}
