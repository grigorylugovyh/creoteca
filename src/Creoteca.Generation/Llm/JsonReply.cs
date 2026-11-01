using System.Text.Json;

namespace Creoteca.Generation.Llm;

public sealed record JsonReplyResult<T>(T? Value, string? Error);

public static class JsonReply
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static JsonReplyResult<T> Parse<T>(string text)
    {
        var json = Unfence(text);
        try
        {
            var value = JsonSerializer.Deserialize<T>(json, Options);
            return value is null ? new(default, "Response is empty JSON") : new(value, null);
        }
        catch (JsonException e)
        {
            return new(default, $"Response is not valid JSON for the expected format: {e.Message}");
        }
    }

    public static string Unfence(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```"))
            return trimmed;
        var firstLine = trimmed.IndexOf('\n');
        var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        return firstLine < 0 || lastFence <= firstLine ? trimmed : trimmed[(firstLine + 1)..lastFence].Trim();
    }
}
