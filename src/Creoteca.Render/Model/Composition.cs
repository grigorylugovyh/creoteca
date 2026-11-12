using System.Text.Json;

namespace Creoteca.Render.Model;

public sealed record GeometryBox(double X, double Y, double W, double H);

public sealed record Composition(string Format, int Duration, string Html, string Css, string Js, IReadOnlyDictionary<string, IReadOnlyDictionary<string, GeometryBox>>? Geometry = null)
{
    public static Composition Parse(string json) =>
        JsonSerializer.Deserialize<Composition>(json, JsonSerializerOptions.Web) ?? throw new JsonException("Composition is empty");

    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);
}
