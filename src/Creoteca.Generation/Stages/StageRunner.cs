using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Stages;

public sealed record StageCall(
    string Stage,
    PromptTemplate Prompt,
    IReadOnlyDictionary<string, string> Variables,
    string Model,
    object Input,
    PromptTemplate FixPrompt,
    double Temperature = 0.7,
    int MaxFixAttempts = 2,
    JsonElement? Schema = null,
    bool JsonMode = false,
    int? MaxOutputTokens = null,
    string? ReasoningEffort = null,
    IReadOnlyList<DataContent>? Images = null,
    IReadOnlyList<ChatMessage>? FollowUp = null);

public sealed record StageCheck<T>(T? Value, IReadOnlyList<string> Errors, IReadOnlyList<string>? Warnings = null, IReadOnlyList<string>? Notes = null);

public sealed record StageResult<T>(T? Value, bool Success, string RunId, decimal Cost, IReadOnlyList<string> Errors, IReadOnlyList<string>? Warnings = null);

public sealed class StageRunner(LlmClient llm, RunStore runs)
{
    public RunStore Runs { get; } = runs;

    public const int DefaultMaxOutputTokens = 32_000;

    public Task<StageResult<T>> RunAsync<T>(StageCall call, Func<string, StageCheck<T>> check, Action<RunStore.RunWriter, T>? onSuccess = null) =>
        RunAsync(call, (_, reply) => Task.FromResult(check(reply)), onSuccess);

    public async Task<StageResult<T>> RunAsync<T>(StageCall call, Func<RunStore.RunWriter, string, Task<StageCheck<T>>> check, Action<RunStore.RunWriter, T>? onSuccess = null)
    {
        var run = Runs.Start(call.Stage, call.Prompt.Name, call.Prompt.Version, call.Model, call.Temperature, call.Input);
        var prompt = call.Prompt.Render(call.Variables);
        var messages = new List<ChatMessage> { new(ChatRole.User, [new TextContent(prompt), .. call.Images ?? []]) };
        messages.AddRange(call.FollowUp ?? []);
        var nextPrompt = messages[^1].Text;
        IReadOnlyList<string> errors = [];

        for (var attempt = 0; attempt <= call.MaxFixAttempts; attempt++)
        {
            var reply = await llm.CompleteAsync(messages, call.Model, call.Schema, call.Temperature, call.JsonMode, call.MaxOutputTokens ?? DefaultMaxOutputTokens, call.ReasoningEffort);
            if (reply.Truncated)
            {
                var cut = $"Ответ обрезан на {reply.OutputTokens} токенах ответа, лимит {call.MaxOutputTokens ?? DefaultMaxOutputTokens}: модель не уложилась в лимит";
                if (string.IsNullOrWhiteSpace(reply.Text) && attempt < call.MaxFixAttempts)
                {
                    run.AddAttempt(nextPrompt, reply, false, $"{cut}, ушла в рассуждения без ответа; спрашиваем заново", []);
                    continue;
                }
                run.AddAttempt(nextPrompt, reply, false, cut, []);
                run.Complete(false, null);
                return new(default, false, run.Record.RunId, run.Record.TotalCost, [cut]);
            }
            StageCheck<T> result;
            try
            {
                result = await check(run, reply.Text);
            }
            catch (Exception e)
            {
                run.AddAttempt(nextPrompt, reply, false, $"Check failed: {e.GetType().Name}: {e.Message}", []);
                run.Complete(false, null);
                throw;
            }
            errors = result.Errors;
            var warnings = result.Warnings ?? [];
            var parseError = result.Value is null ? errors.FirstOrDefault() ?? "Response could not be parsed" : null;
            var notes = result.Notes ?? [];
            run.AddAttempt(nextPrompt, reply, parseError is null, parseError, parseError is null ? [.. errors, .. warnings, .. notes.Select(n => $"note: {n}")] : []);

            if (parseError is null && errors.Count == 0 && (warnings.Count == 0 || attempt == call.MaxFixAttempts))
            {
                onSuccess?.Invoke(run, result.Value!);
                run.Complete(true, result.Value);
                return new(result.Value, true, run.Record.RunId, run.Record.TotalCost, [], [.. warnings, .. notes]);
            }

            nextPrompt = call.FixPrompt.Render(new Dictionary<string, string> { ["errors"] = string.Join("\n", errors.Concat(warnings).Select(e => $"- {e}")) });
            messages.Add(new ChatMessage(ChatRole.Assistant, reply.Text));
            messages.Add(new ChatMessage(ChatRole.User, nextPrompt));
        }

        run.Complete(false, null);
        return new(default, false, run.Record.RunId, run.Record.TotalCost, errors);
    }
}
