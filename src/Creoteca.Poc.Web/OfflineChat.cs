using Microsoft.Extensions.AI;

namespace Creoteca.Poc.Web;

public sealed class FakeLlm(string repliesRoot) : IChatClient
{
    static readonly (string Marker, string Stage)[] Markers =
    [
        ("фоторедактор", "asset-review"),
        ("эксперт по оценке рекламы", "review"),
        ("ревьюер моушн-дизайна", "art-review"),
        ("аналитик рекламного агентства", "ingest"),
        ("Составь бриф", "brief"),
        ("предложи 3 идеи", "concepts"),
        ("Напиши сценарий", "script"),
        ("стратег", "brief"),
        ("креативный директор", "concepts"),
        ("сценарист", "script"),
        ("фронтенд-разработчик", "composition"),
        ("арт-директор", "direction"),
        ("моушн-дизайнер", "scene-plan"),
        ("иллюстратор", "illustration"),
    ];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var prompt = messages.First().Text ?? "";
        var stage = Markers.FirstOrDefault(m => prompt.Contains(m.Marker, StringComparison.OrdinalIgnoreCase)).Stage
            ?? throw new InvalidOperationException("Offline mode cannot tell the stage of this prompt");
        var text = File.ReadAllText(Path.Combine(repliesRoot, $"{stage}.txt"));
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = options?.ModelId,
            Usage = new UsageDetails { InputTokenCount = 1000, OutputTokenCount = 200 },
        });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

public sealed class MissingKeyChatClient : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("OPENROUTER_API_KEY is not set");

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("OPENROUTER_API_KEY is not set");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
