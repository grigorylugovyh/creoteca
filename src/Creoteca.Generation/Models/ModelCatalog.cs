using System.Globalization;
using System.Text.Json;

namespace Creoteca.Generation.Models;

public sealed record ModelInfo(string Id, decimal PromptPrice, decimal CompletionPrice, int ContextLength, IReadOnlyList<string> SupportedParameters)
{
    public decimal Cost(long inputTokens, long outputTokens) => inputTokens * PromptPrice + outputTokens * CompletionPrice;
}

public sealed class ModelCatalog(IReadOnlyDictionary<string, ModelInfo> models)
{
    public static ModelCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var models = new Dictionary<string, ModelInfo>();
        foreach (var m in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var pricing = m.GetProperty("pricing");
            var id = m.GetProperty("id").GetString()!;
            models[id] = new ModelInfo(
                id,
                decimal.Parse(pricing.GetProperty("prompt").GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture),
                decimal.Parse(pricing.GetProperty("completion").GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture),
                m.TryGetProperty("context_length", out var context) && context.ValueKind == JsonValueKind.Number ? context.GetInt32() : 0,
                m.TryGetProperty("supported_parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array
                    ? parameters.EnumerateArray().Select(p => p.GetString()!).ToList()
                    : []);
        }
        return new ModelCatalog(models);
    }

    public static async Task<ModelCatalog> LoadAsync(HttpClient http, string baseUrl) =>
        Parse(await http.GetStringAsync($"{baseUrl.TrimEnd('/')}/models"));

    public bool TryGet(string id, out ModelInfo model) => models.TryGetValue(id, out model!);

    public ModelInfo Get(string id) =>
        models.TryGetValue(id, out var model) ? model : throw new KeyNotFoundException($"Model '{id}' is not in the OpenRouter catalog");
}
