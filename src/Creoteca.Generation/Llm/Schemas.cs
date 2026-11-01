using System.Text.Json;

namespace Creoteca.Generation.Llm;

public static class Schemas
{
    public static JsonElement Load(string name)
    {
        using var stream = typeof(Schemas).Assembly.GetManifestResourceStream($"Creoteca.Generation.Schemas.{name}.schema.json")
            ?? throw new InvalidOperationException($"Schema {name} is not embedded");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.Clone();
    }
}
