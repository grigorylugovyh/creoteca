using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Text.Json;
using Creoteca.Generation.Models;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Llm;

public sealed record LlmReply(string Text, long InputTokens, long OutputTokens, TimeSpan Latency, decimal Cost, string CostSource, bool Truncated = false);

public sealed class LlmClient(IChatClient chat, ModelCatalog catalog)
{
    public ModelCatalog Catalog { get; } = catalog;

    public const int Attempts = 3;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(10);

    public async Task<LlmReply> CompleteAsync(IList<ChatMessage> messages, string model, JsonElement? schema, double temperature, bool jsonMode = false, int? maxOutputTokens = null, string? reasoningEffort = null)
    {
        var options = new ChatOptions
        {
            ModelId = model,
            Temperature = (float)temperature,
            MaxOutputTokens = maxOutputTokens,
            RawRepresentationFactory = reasoningEffort is null ? null : _ => new OpenAI.Chat.ChatCompletionOptions { ReasoningEffortLevel = new OpenAI.Chat.ChatReasoningEffortLevel(reasoningEffort) },
            ResponseFormat = schema is { } s ? ChatResponseFormat.ForJsonSchema(s, "response") : jsonMode ? ChatResponseFormat.Json : null,
        };

        var stopwatch = new Stopwatch();
        var updates = new List<ChatResponseUpdate>();
        for (var attempt = 1; ; attempt++)
        {
            stopwatch.Restart();
            updates.Clear();
            try
            {
                await foreach (var update in chat.GetStreamingResponseAsync(messages, options))
                    updates.Add(update);
                break;
            }
            catch (Exception e) when (attempt < Attempts && Transient(e))
            {
                await Task.Delay(RetryDelay * attempt);
            }
        }
        stopwatch.Stop();
        var response = updates.ToChatResponse();

        var input = response.Usage?.InputTokenCount ?? 0;
        var output = response.Usage?.OutputTokenCount ?? 0;
        var providerCost = updates.Select(u => ProviderCost(u.RawRepresentation)).LastOrDefault(c => c is not null);
        return new LlmReply(
            response.Text,
            input,
            output,
            stopwatch.Elapsed,
            providerCost ?? Catalog.Get(model).Cost(input, output),
            providerCost is null ? "computed" : "provider",
            response.FinishReason == ChatFinishReason.Length);
    }

    static bool Transient(Exception e) => e switch
    {
        ArgumentOutOfRangeException a => a.Message.Contains("ChatFinishReason"),
        System.ClientModel.ClientResultException r => r.Status is 0 or 408 or 429 or >= 500,
        HttpRequestException or IOException => true,
        _ => false,
    };

    static decimal? ProviderCost(object? raw)
    {
        if (raw is not IPersistableModel<object> model)
            return null;
        try
        {
            using var doc = JsonDocument.Parse(model.Write(ModelReaderWriterOptions.Json));
            return doc.RootElement.TryGetProperty("usage", out var usage)
                && usage.TryGetProperty("cost", out var cost)
                && cost.ValueKind == JsonValueKind.Number
                ? cost.GetDecimal()
                : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
