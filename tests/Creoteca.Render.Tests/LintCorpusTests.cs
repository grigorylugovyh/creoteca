using Creoteca.Render.Model;
using Creoteca.Render.Validation;

namespace Creoteca.Render.Tests;

public class LintCorpusTests
{
    static Composition Sample() => new("9x16", 15,
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.html")),
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.css")),
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.js")));

    static string Save(string root, string name, Composition composition)
    {
        var project = Path.Combine(root, name, "project");
        Directory.CreateDirectory(project);
        foreach (var file in Directory.GetFiles(Repo.Path("fixtures/scenes/assets")))
        {
            Directory.CreateDirectory(Path.Combine(project, "assets"));
            File.Copy(file, Path.Combine(project, "assets", Path.GetFileName(file)));
        }
        var path = Path.Combine(project, "composition.json");
        File.WriteAllText(path, composition.ToJson());
        return path;
    }

    [Fact]
    public async Task CountsHowManyCompositionsEachRuleFlags()
    {
        var root = Path.Combine(Path.GetTempPath(), $"creoteca-corpus-{Guid.NewGuid():N}");
        var clean = Save(root, "clean", Sample());
        var small = Save(root, "small", Sample() with { Css = Sample().Css + ".cta { font-size: 24px; }" });

        var results = await LintCorpus.LintAsync([(clean, "vk"), (small, "vk")], TestTargets.Profiles);
        var summary = LintCorpus.Summary(results);

        Assert.Empty(results.Single(r => r.Path == clean).Errors);
        Assert.Contains(results.Single(r => r.Path == small).Errors, e => e.Code == "text.small");
        Assert.Contains("2 compositions, 1 clean", summary);
        Assert.Contains("text.small: 1", summary);
        Assert.Contains(small, summary);
    }
}
