using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Tests;

public class LlmClientTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));

    sealed class StreamOnlyChat : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("long answers must be streamed");

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Лист ");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "зеленеет");
            var last = ModelReaderWriter.Read<OpenAI.Chat.StreamingChatCompletionUpdate>(BinaryData.FromString(
                """{ "id": "gen-1", "object": "chat.completion.chunk", "created": 1, "model": "anthropic/claude-sonnet-5.5", "choices": [], "usage": { "prompt_tokens": 1000, "completion_tokens": 200, "total_tokens": 1200, "cost": 12.5 } }"""));
            yield return new ChatResponseUpdate { Contents = [new UsageContent(new UsageDetails { InputTokenCount = 1000, OutputTokenCount = 200 })], RawRepresentation = last };
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task ProviderErrorIsRetriedAndOtherErrorsAreNot()
    {
        var chat = new FakeChatClient(FakeChatClient.ProviderError, FakeChatClient.ProviderError, "Лист зеленеет", FakeChatClient.Broken);
        var client = new LlmClient(chat, Catalog) { RetryDelay = TimeSpan.Zero };

        var reply = await client.CompleteAsync([new ChatMessage(ChatRole.User, "?")], "anthropic/claude-sonnet-5.5", null, 0);

        Assert.Equal("Лист зеленеет", reply.Text);
        Assert.Equal(3, chat.Calls.Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompleteAsync([new ChatMessage(ChatRole.User, "?")], "anthropic/claude-sonnet-5.5", null, 0));
        Assert.Equal(4, chat.Calls.Count);
    }

    [Fact]
    public async Task ProviderErrorThatRepeatsIsReported()
    {
        var chat = new FakeChatClient(Enumerable.Repeat(FakeChatClient.ProviderError, LlmClient.Attempts).ToArray());
        var client = new LlmClient(chat, Catalog) { RetryDelay = TimeSpan.Zero };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.CompleteAsync([new ChatMessage(ChatRole.User, "?")], "anthropic/claude-sonnet-5.5", null, 0));
        Assert.Equal(LlmClient.Attempts, chat.Calls.Count);
    }

    [Fact]
    public async Task ReplyIsStreamedAndCostComesFromTheLastChunk()
    {
        var reply = await new LlmClient(new StreamOnlyChat(), Catalog).CompleteAsync([new ChatMessage(ChatRole.User, "?")], "anthropic/claude-sonnet-5.5", null, 0);

        Assert.Equal("Лист зеленеет", reply.Text);
        Assert.Equal(1000, reply.InputTokens);
        Assert.Equal(200, reply.OutputTokens);
        Assert.Equal(12.5m, reply.Cost);
        Assert.Equal("provider", reply.CostSource);
    }

    [Fact]
    public async Task ReplyKnowsItWasCutAtTheTokenLimit()
    {
        var chat = new FakeChatClient("{\"title\":", "{}");
        chat.Truncated.Add(0);
        var llm = new LlmClient(chat, Catalog);

        var cut = await llm.CompleteAsync([new ChatMessage(ChatRole.User, "?")], "anthropic/claude-sonnet-5.5", null, 0);
        var whole = await llm.CompleteAsync([new ChatMessage(ChatRole.User, "?")], "anthropic/claude-sonnet-5.5", null, 0);

        Assert.True(cut.Truncated);
        Assert.False(whole.Truncated);
    }
}
