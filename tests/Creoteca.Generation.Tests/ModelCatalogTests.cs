using Creoteca.Generation.Models;

namespace Creoteca.Generation.Tests;

public class ModelCatalogTests
{
    static ModelCatalog Catalog() => ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));

    static OpenRouterOptions Options(params string[] ids) =>
        new() { BaseUrl = "https://openrouter.ai/api/v1", Models = ids.Select(id => new ModelEntry(id, "strong")).ToList() };

    [Fact]
    public void ParsesPricesPerToken()
    {
        var sonnet = Catalog().Get("anthropic/claude-sonnet-5.5");

        Assert.Equal(0.000002m, sonnet.PromptPrice);
        Assert.Equal(0.00001m, sonnet.CompletionPrice);
        Assert.Contains("structured_outputs", sonnet.SupportedParameters);
    }

    [Fact]
    public void ParsesPolzaPricesPerMillionInRubles()
    {
        var catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/polza/models.json")));
        var sonnet = catalog.Get("anthropic/claude-sonnet-5.5");

        Assert.Equal(0.0002431086m, sonnet.PromptPrice);
        Assert.Equal(0.001215543m, sonnet.CompletionPrice);
        Assert.Contains("reasoning_effort", sonnet.SupportedParameters);
        Assert.Equal("₽", catalog.Currency);
        Assert.Equal("$", Catalog().Currency);
    }

    [Fact]
    public void ComputesCostFromTokens()
    {
        var sonnet = Catalog().Get("anthropic/claude-sonnet-5.5");

        Assert.Equal(0.004m, sonnet.Cost(1000, 200));
    }

    [Fact]
    public void ConfiguredModelsPassVerification()
    {
        var options = Options("anthropic/claude-sonnet-5.5", "deepseek/deepseek-v4.1-flash");
        var stages = new Dictionary<string, string> { ["Brief"] = "anthropic/claude-sonnet-5.5", ["Ingest"] = "deepseek/deepseek-v4.1-flash" };

        ModelRegistry.Verify(options, stages, Catalog());
    }

    [Fact]
    public void UnknownModelFailsVerification()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ModelRegistry.Verify(Options("anthropic/claude-sonnet-9"), new Dictionary<string, string>(), Catalog()));

        Assert.Contains("anthropic/claude-sonnet-9", error.Message);
    }

    [Fact]
    public void FreeModelFailsVerification()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ModelRegistry.Verify(Options("recursive/flint-v1.0:free"), new Dictionary<string, string>(), Catalog()));

        Assert.Contains(":free", error.Message);
    }

    [Fact]
    public void StageModelMustBeInConfiguredList()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ModelRegistry.Verify(Options("anthropic/claude-sonnet-5.5"), new Dictionary<string, string> { ["Ingest"] = "deepseek/deepseek-v4.1-flash" }, Catalog()));

        Assert.Contains("Ingest", error.Message);
    }
}
