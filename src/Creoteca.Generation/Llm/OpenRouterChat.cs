using System.ClientModel;
using Creoteca.Generation.Models;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Creoteca.Generation.Llm;

public static class OpenRouterChat
{
    public static IChatClient Create(OpenRouterOptions options, string apiKey) =>
        new OpenAI.Chat.ChatClient(options.Models.First().Id, new ApiKeyCredential(apiKey), new OpenAIClientOptions { Endpoint = new Uri(options.BaseUrl), NetworkTimeout = TimeSpan.FromMinutes(20) })
            .AsIChatClient();
}
