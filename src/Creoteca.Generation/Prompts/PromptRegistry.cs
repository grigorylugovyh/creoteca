using System.Text.RegularExpressions;

namespace Creoteca.Generation.Prompts;

public sealed partial class PromptRegistry(string root)
{
    public string Root { get; } = root;

    public IReadOnlyList<PromptTemplate> List(string stage)
    {
        var dir = Path.Combine(Root, stage);
        if (!Directory.Exists(dir))
            return [];
        return Directory.GetFiles(dir, "*.md")
            .Select(Load)
            .OrderBy(p => p.Name).ThenBy(p => p.Version)
            .ToList();
    }

    public PromptTemplate Get(string stage, string name, int version) =>
        Load(Path.Combine(Root, stage, $"{name}.v{version}.md"));

    public PromptTemplate Latest(string stage, string name) =>
        List(stage).Where(p => p.Name == name).MaxBy(p => p.Version)
        ?? throw new FileNotFoundException($"No prompt {stage}/{name} in {Root}");

    static PromptTemplate Load(string path)
    {
        var file = FileName().Match(Path.GetFileName(path));
        if (!file.Success)
            throw new InvalidOperationException($"Prompt file name must be name.vN.md: {path}");

        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        var header = Header().Match(text);
        if (!header.Success)
            throw new InvalidOperationException($"Prompt {path} has no metadata block");

        var meta = header.Groups[1].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim());

        return new PromptTemplate(
            meta.GetValueOrDefault("stage") ?? throw new InvalidOperationException($"Prompt {path} has no stage"),
            file.Groups[1].Value,
            int.Parse(file.Groups[2].Value),
            meta.GetValueOrDefault("format") ?? throw new InvalidOperationException($"Prompt {path} has no format"),
            meta.GetValueOrDefault("changes") ?? "",
            text[header.Length..],
            meta.GetValueOrDefault("schema"));
    }

    [GeneratedRegex(@"^(.+)\.v(\d+)\.md$")]
    private static partial Regex FileName();

    [GeneratedRegex(@"^---\n(.*?)\n---\n", RegexOptions.Singleline)]
    private static partial Regex Header();
}
