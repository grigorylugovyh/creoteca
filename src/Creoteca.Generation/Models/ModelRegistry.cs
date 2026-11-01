namespace Creoteca.Generation.Models;

public static class ModelRegistry
{
    public static void Verify(OpenRouterOptions options, IReadOnlyDictionary<string, string> stageModels, ModelCatalog catalog)
    {
        var problems = new List<string>();
        foreach (var model in options.Models)
        {
            if (model.Id.EndsWith(":free", StringComparison.Ordinal))
                problems.Add($"Model '{model.Id}' is a :free variant, providers may train on its inputs");
            else if (!catalog.TryGet(model.Id, out _))
                problems.Add($"Model '{model.Id}' is not in the OpenRouter catalog");
        }

        var configured = options.Models.Select(m => m.Id).ToHashSet();
        foreach (var (stage, model) in stageModels)
            if (!configured.Contains(model))
                problems.Add($"Stage {stage} uses '{model}', which is not in OpenRouter:Models");

        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, problems));
    }
}
