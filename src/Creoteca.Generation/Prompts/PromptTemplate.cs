using System.Text.RegularExpressions;

namespace Creoteca.Generation.Prompts;

public sealed partial record PromptTemplate(string Stage, string Name, int Version, string Format, string Changes, string Body, string? Schema = null)
{
    public string Key => $"{Stage}/{Name}.v{Version}";

    public string SchemaOr(string fallback) => Schema ?? fallback;

    public string Render(IReadOnlyDictionary<string, string> variables)
    {
        var missing = Placeholder().Matches(Body).Select(m => m.Groups[1].Value).Where(v => !variables.ContainsKey(v)).Distinct().ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"Prompt {Key} needs variables: {string.Join(", ", missing)}");

        var text = Body;
        foreach (var (name, value) in variables)
            text = text.Replace("{{" + name + "}}", value);
        return text;
    }

    [GeneratedRegex(@"\{\{([A-Za-z0-9_]+)\}\}")]
    private static partial Regex Placeholder();
}
