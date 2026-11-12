namespace Creoteca.Generation.Models;

public sealed record ModelEntry(string Id, string Tier);

public sealed class OpenRouterOptions
{
    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";

    public string ApiKeyVariable { get; set; } = "OPENROUTER_API_KEY";

    public List<ModelEntry> Models { get; set; } = [];
}
