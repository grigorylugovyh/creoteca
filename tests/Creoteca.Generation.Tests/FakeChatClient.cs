using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Tests;

sealed class FakeChatClient(params string[] replies) : IChatClient
{
    public const string ProviderError = "!provider-error";
    public const string Broken = "!broken";

    readonly Queue<string> replies = new(replies);

    public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    public HashSet<int> Truncated { get; } = [];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls.Add((messages.ToList(), options));
        var text = replies.Dequeue();
        if (text == ProviderError)
            throw new ArgumentOutOfRangeException("value", "error", "Unknown ChatFinishReason value.");
        if (text == Broken)
            throw new InvalidOperationException("broken");
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = options?.ModelId,
            FinishReason = Truncated.Contains(Calls.Count - 1) ? ChatFinishReason.Length : ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 1000, OutputTokenCount = 200 },
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
            yield return update;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
