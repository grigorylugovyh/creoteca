using System.Globalization;
using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Stages;

public sealed record ArtScore(int Score, string Comment);

public sealed record ArtFix(string Target, string Problem, string Fix);

public sealed record ArtSignature(string Status, string Comment);

public sealed record ArtReview(ArtScore Harmony, ArtScore Flow, ArtScore Devices, ArtScore Composition, ArtScore Readability, List<ArtFix> Fixes, ArtScore? Density = null, ArtScore? Distinctness = null, ArtScore? Tone = null, ArtSignature? Signature = null)
{
    public List<string>? Notes { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public byte[]? Sheet { get; init; }

    public double Overall => Weighted.Where(w => w.Score is not null).Sum(w => w.Score!.Score * w.Weight) / Weighted.Where(w => w.Score is not null).Sum(w => w.Weight);

    IEnumerable<(ArtScore? Score, double Weight)> Weighted => [(Harmony, 1), (Flow, 1), (Devices, 1), (Composition, 1), (Readability, 1), (Tone, 1), (Density, 0.5), (Distinctness, 0.5)];
}

public sealed class ArtReviewStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "ArtReview";
    public const double PassScore = 4.2;
    public const int Frames = 12;
    public const int MaxFixes = 6;
    public static readonly string[] SignatureStatuses = ["done", "weak", "absent", "none"];
    public const int MaxOutputTokens = 8000;

    public async Task<StageResult<ArtReview>> RunAsync(Composition composition, string projectDirectory, RenderTarget target, VideoScript script, CreativeDirection? direction, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        prompt ??= prompts.Latest("art-review", "default");
        var times = Enumerable.Range(0, Frames).Select(i => Math.Round(i * (target.Duration - 0.5) / (Frames - 1), 1)).ToArray();
        byte[] sheet;
        MotionReport motion;
        List<string> notes;
        await using (var session = await PlayerSession.OpenCompositionAsync(composition, projectDirectory, target))
        {
            sheet = await session.ContactSheetAsync(times, columns: 4, cellWidth: target.Width >= target.Height ? 360 : 270);
            motion = await session.MotionAsync();
            notes = CompositionLinter.Notes(motion).Select(n => n.Message).ToList();
        }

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
                ["motion"] = Describe(motion, notes),
            },
            model,
            new { sourceRun = sourceRunId, target, times, script, direction },
            prompts.Latest("shared", "fix"),
            Temperature: 0.3,
            Schema: Schemas.Load(prompt.SchemaOr("art-review")),
            MaxOutputTokens: MaxOutputTokens,
            Images: [new DataContent(sheet, "image/png")]);
        var saved = false;
        return await runner.RunAsync(call, (run, reply) =>
        {
            if (!saved)
                File.WriteAllBytes(Path.Combine(run.Directory, "sheet.png"), sheet);
            saved = true;
            var check = Check(reply);
            return Task.FromResult(check with { Value = check.Value is null ? null : check.Value with { Notes = notes, Sheet = sheet } });
        });
    }

    public static string Describe(MotionReport motion, IReadOnlyList<string> notes)
    {
        var lines = new List<string> { "Кривые: " + string.Join(", ", motion.Tweens.GroupBy(t => t.Ease).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}")), "", "Анимации по времени начала:" };
        lines.AddRange(motion.Tweens.OrderBy(t => t.Start).Select(t => $"{Number(t.Start)}–{Number(t.Start + t.Duration)} с {t.Target}: {string.Join(", ", t.Properties)} — {t.Ease}"));
        lines.Add("");
        lines.Add("Видимых элементов в кадре: " + string.Join(", ", motion.Density.Where(d => Math.Abs(d.Time - Math.Round(d.Time)) < 1e-6).Select(d => $"{Number(d.Time)} с — {d.Elements}")));
        lines.Add("");
        lines.Add(notes.Count == 0 ? "Замечаний проверки движения нет." : "Замечания проверки движения:");
        lines.AddRange(notes.Select(n => $"- {n}"));
        return string.Join("\n", lines);
    }

    static string Number(double value) => Math.Round(value, 1).ToString("0.0", CultureInfo.InvariantCulture);

    static StageCheck<ArtReview> Check(string reply)
    {
        var parsed = JsonReply.Parse<ArtReview>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var review = parsed.Value!;
        var errors = new List<string>();
        foreach (var (name, score) in new[] { ("harmony", review.Harmony), ("flow", review.Flow), ("devices", review.Devices), ("composition", review.Composition), ("readability", review.Readability), ("density", review.Density), ("distinctness", review.Distinctness), ("tone", review.Tone) })
        {
            if (score is null)
            {
                if (name is not ("density" or "distinctness" or "tone"))
                    errors.Add($"/{name}: is required");
            }
            else if (score.Score is < 1 or > 5)
                errors.Add($"/{name}/score: must be from 1 to 5, got {score.Score}");
        }
        if (review.Signature is { } signature && !SignatureStatuses.Contains(signature.Status))
            errors.Add($"/signature/status: \"{signature.Status}\" is not known, use one of: {string.Join(", ", SignatureStatuses)}");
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
