using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record HookReading(string Hook, string About, string Audience, string Offer);

public sealed record HookReadings(List<HookReading> Readings);

public sealed record HookVerdict(string Hook, bool Understood, string Reason, bool Answers = true);

public sealed record HookVerdicts(List<HookVerdict> Verdicts);

public sealed class HookTest(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "HookTest";

    public async Task<List<(int Index, HookReading Reading, HookVerdict Verdict)>> FailuresAsync(Brief brief, string model)
    {
        var hooks = brief.Avatar?.Hooks ?? [];
        var blind = prompts.Latest("hook-test", "blind");
        var reading = await runner.RunAsync(new StageCall(
            StageName,
            blind,
            new Dictionary<string, string> { ["hooks"] = string.Join("\n", hooks.Select(h => $"- {h}")) },
            model,
            new { hooks },
            prompts.Latest("shared", "fix"),
            Temperature: 0.3,
            Schema: Schemas.Load(blind.SchemaOr("hook-reading"))), reply => Check<HookReadings>(reply, r => r.Readings.Select(x => x.Hook), hooks));
        if (reading.Value is not { } readings)
            return [];

        var judge = prompts.Latest("hook-test", "judge");
        var intent = new { product = brief.Product?.Description, audience = brief.Avatar?.Who, benefit = brief.Lead?.Benefit, offer = brief.MainOffer?.Text, hookStyle = brief.Avatar?.HookStyle ?? "situation" };
        var verdict = await runner.RunAsync(new StageCall(
            StageName,
            judge,
            new Dictionary<string, string>
            {
                ["intent"] = JsonSerializer.Serialize(intent, PromptJson.Options),
                ["readings"] = JsonSerializer.Serialize(readings.Readings, PromptJson.Options),
            },
            model,
            new { intent, readings },
            prompts.Latest("shared", "fix"),
            Temperature: 0.2,
            Schema: Schemas.Load(judge.SchemaOr("hook-verdict"))), reply => Check<HookVerdicts>(reply, v => v.Verdicts.Select(x => x.Hook), hooks));
        if (verdict.Value is not { } verdicts)
            return [];

        return [.. hooks.Select((hook, i) => (Index: i, Reading: readings.Readings.First(r => r.Hook == hook), Verdict: verdicts.Verdicts.First(v => v.Hook == hook)))
            .Where(x => !x.Verdict.Understood || !x.Verdict.Answers && brief.Avatar?.HookStyle != "product")];
    }

    static StageCheck<T> Check<T>(string reply, Func<T, IEnumerable<string>> hooksOf, IReadOnlyList<string> hooks) where T : class
    {
        var parsed = JsonReply.Parse<T>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);
        var missing = hooks.Except(hooksOf(parsed.Value!)).ToList();
        return new(parsed.Value, missing.Count == 0 ? [] : [$"answer for every hook exactly as written, missing: {string.Join(" | ", missing)}"]);
    }
}
