using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record StepClaim(string StepId, bool Supported, string Reason);

public sealed record StepClaims(List<StepClaim> Claims);

public sealed class ClaimCheck(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "ClaimCheck";
    const int MaxSourceText = 12_000;

    public async Task<List<(int Index, ScriptStep Step, StepClaim Claim)>> FailuresAsync(VideoScript script, string facts, string source, string model)
    {
        var site = Verbatim.Normalize($"{source}\n{facts}");
        var all = script.Steps ?? [];
        var steps = all.Where(s => !site.Contains(Verbatim.Normalize(s.ScreenText ?? ""))).ToList();
        if (steps.Count == 0)
            return [];
        var ids = steps.Select(s => s.Id).ToList();
        var prompt = prompts.Latest("claim-check", "default");
        var result = await runner.RunAsync(new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["steps"] = string.Join("\n", steps.Select(s => $"- {s.Id}: {s.ScreenText}")),
                ["facts"] = facts,
                ["source"] = source.Length > MaxSourceText ? source[..MaxSourceText] : source,
            },
            model,
            new { steps = steps.Select(s => new { s.Id, s.ScreenText }) },
            prompts.Latest("shared", "fix"),
            Temperature: 0.2,
            Schema: Schemas.Load(prompt.SchemaOr("claim-check"))), reply =>
        {
            var parsed = JsonReply.Parse<StepClaims>(reply);
            if (parsed.Error is not null)
                return new StageCheck<StepClaims>(null, [parsed.Error]);
            var missing = ids.Except((parsed.Value!.Claims ?? []).Select(c => c.StepId)).ToList();
            return new(parsed.Value, missing.Count == 0 ? [] : [$"give a verdict for every step, missing: {string.Join(", ", missing)}"]);
        });
        if (result.Value is not { } claims)
            return [];
        return [.. all.Select((step, i) => (Index: i, Step: step, Claim: (claims.Claims ?? []).FirstOrDefault(c => c.StepId == step.Id))).Where(x => x.Claim is { Supported: false }).Select(x => (x.Index, x.Step, x.Claim!))];
    }
}
