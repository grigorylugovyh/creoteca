using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Tests;

public class PromptRegistryTests
{
    static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"creoteca-prompts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "brief"));
        File.WriteAllText(Path.Combine(root, "brief", "default.v1.md"), """
            ---
            stage: brief
            format: json
            changes: первая версия
            ---
            Сайт: {{facts}}
            Тон: {{tone}}
            """);
        File.WriteAllText(Path.Combine(root, "brief", "default.v2.md"), """
            ---
            stage: brief
            format: json
            changes: короче
            ---
            {{facts}}
            """);
        return root;
    }

    [Fact]
    public void LoadsMetadataAndBody()
    {
        var prompt = new PromptRegistry(CreateRoot()).Get("brief", "default", 1);

        Assert.Equal("brief", prompt.Stage);
        Assert.Equal("default", prompt.Name);
        Assert.Equal(1, prompt.Version);
        Assert.Equal("json", prompt.Format);
        Assert.Equal("первая версия", prompt.Changes);
        Assert.StartsWith("Сайт: {{facts}}", prompt.Body);
    }

    [Fact]
    public void SchemaComesFromMetadataWithStageDefault()
    {
        var root = CreateRoot();
        File.WriteAllText(Path.Combine(root, "brief", "default.v3.md"), "---\nstage: brief\nformat: json\nschema: brief-v2\nchanges: аватар\n---\n{{facts}}\n");
        var registry = new PromptRegistry(root);

        Assert.Equal("brief-v2", registry.Get("brief", "default", 3).Schema);
        Assert.Null(registry.Get("brief", "default", 1).Schema);
        Assert.Equal("brief-v2", registry.Get("brief", "default", 3).SchemaOr("brief"));
        Assert.Equal("brief", registry.Get("brief", "default", 1).SchemaOr("brief"));
    }

    [Fact]
    public void RendersVariablesByPlainReplacement()
    {
        var prompt = new PromptRegistry(CreateRoot()).Get("brief", "default", 1);

        var text = prompt.Render(new Dictionary<string, string> { ["facts"] = "{\"a\":1}", ["tone"] = "дружелюбный" });

        Assert.Equal("Сайт: {\"a\":1}\nТон: дружелюбный", text.Replace("\r\n", "\n").Trim());
    }

    [Fact]
    public void MissingVariableIsAnError()
    {
        var prompt = new PromptRegistry(CreateRoot()).Get("brief", "default", 1);

        var error = Assert.Throws<InvalidOperationException>(() => prompt.Render(new Dictionary<string, string> { ["facts"] = "x" }));
        Assert.Contains("tone", error.Message);
    }

    [Fact]
    public void ListsVersionsAndLatest()
    {
        var registry = new PromptRegistry(CreateRoot());

        Assert.Equal([1, 2], registry.List("brief").Where(p => p.Name == "default").Select(p => p.Version));
        Assert.Equal(2, registry.Latest("brief", "default").Version);
    }

    [Fact]
    public void RepositoryPromptsAreValid()
    {
        var registry = new PromptRegistry(Repo.Path("prompts"));

        Assert.NotEmpty(registry.List("shared"));
        Assert.All(registry.List("shared"), p => Assert.Contains(p.Format, new[] { "json", "svg", "text" }));
    }
}
