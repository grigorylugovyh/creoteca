using System.Globalization;
using System.Text.Json;

namespace Creoteca.Generation.Models;

public sealed record ModelInfo(string Id, decimal PromptPrice, decimal CompletionPrice, int ContextLength, IReadOnlyList<string> SupportedParameters)
{
    public decimal Cost(long inputTokens, long outputTokens) => inputTokens * PromptPrice + outputTokens * CompletionPrice;
}

public sealed class ModelCatalog(IReadOnlyDictionary<string, ModelInfo> models, string currency = "$")
{
    public string Currency { get; } = currency;

    public static ModelCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var models = new Dictionary<string, ModelInfo>();
        var currency = "$";
        foreach (var m in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var id = m.GetProperty("id").GetString()!;
            var provider = m.TryGetProperty("top_provider", out var top) && top.TryGetProperty("pricing", out _) ? top : m;
            var pricing = provider.GetProperty("pricing");
            var perMillion = pricing.TryGetProperty("prompt_per_million", out _);
            if (!pricing.TryGetProperty(perMillion ? "completion_per_million" : "completion", out _))
                continue;
            if (pricing.TryGetProperty("currency", out var code) && code.GetString() == "RUB")
                currency = "₽";
            models[id] = new ModelInfo(
                id,
                Price(pricing, perMillion ? "prompt_per_million" : "prompt", perMillion),
                Price(pricing, perMillion ? "completion_per_million" : "completion", perMillion),
                m.TryGetProperty("context_length", out var context) && context.ValueKind == JsonValueKind.Number ? context.GetInt32() : 0,
                provider.TryGetProperty("supported_parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array
                    ? parameters.EnumerateArray().Select(p => p.GetString()!).ToList()
                    : []);
        }
        return new ModelCatalog(models, currency);
    }

    static decimal Price(JsonElement pricing, string name, bool perMillion) =>
        decimal.Parse(pricing.GetProperty(name).GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture) / (perMillion ? 1_000_000m : 1m);

    public static async Task<ModelCatalog> LoadAsync(HttpClient http, string baseUrl) =>
        Parse(await http.GetStringAsync($"{baseUrl.TrimEnd('/')}/models"));

    public bool TryGet(string id, out ModelInfo model) => models.TryGetValue(id, out model!);

    public ModelInfo Get(string id) =>
        models.TryGetValue(id, out var model) ? model : throw new KeyNotFoundException($"Model '{id}' is not in the OpenRouter catalog");
}
