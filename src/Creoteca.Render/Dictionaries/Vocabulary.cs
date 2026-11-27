using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Creoteca.Render.Dictionaries;

public sealed record VocabularyParam(string Type, JsonElement Default, string? Description = null, double? Min = null, double? Max = null, IReadOnlyList<string>? Options = null);

public sealed record VocabularyEntry(
    string Id,
    string? Name,
    string? What,
    string? When,
    string? WhenNot,
    string? How,
    string? Text,
    string? Heading,
    string? Body,
    double? Duration,
    string? Ease,
    IReadOnlyDictionary<string, VocabularyParam> Params,
    string? Script,
    string? Example,
    IReadOnlyList<string>? Conflicts = null,
    bool Continuous = false,
    IReadOnlyList<string>? Requires = null);

public sealed partial class Vocabulary(string name, IReadOnlyList<VocabularyEntry> entries)
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    sealed record Description(string? Name, string? What, string? When, string? WhenNot, string? How, string? Text, string? Heading, string? Body, double? Duration, string? Ease, Dictionary<string, VocabularyParam>? Params, List<string>? Conflicts, bool? Continuous, List<string>? Requires);

    public string Name => name;

    public IReadOnlyList<VocabularyEntry> Entries => entries;

    public IEnumerable<string> Ids => entries.Select(e => e.Id);

    public VocabularyEntry? Find(string? id) => entries.FirstOrDefault(e => e.Id == id);

    public static Vocabulary Load(string directory)
    {
        var entries = new List<VocabularyEntry>();
        foreach (var file in Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            Description description;
            try
            {
                description = JsonSerializer.Deserialize<Description>(File.ReadAllText(file), Json) ?? throw new JsonException("empty");
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"{file}: {e.Message}");
            }
            var parameters = description.Params ?? [];
            foreach (var (key, param) in parameters)
                if (Check(param, param.Default) is { } error)
                    throw new InvalidDataException($"{file}: params.{key}: {(Types.Contains(param.Type) ? "default " : "")}{error}");
            string? Read(string suffix) => File.Exists(Path.Combine(directory, id + suffix)) ? File.ReadAllText(Path.Combine(directory, id + suffix)).Trim() : null;
            entries.Add(new(id, description.Name, description.What, description.When, description.WhenNot, description.How, description.Text, description.Heading, description.Body,
                description.Duration, description.Ease, parameters, Read(".js"), Read(".example.js"), description.Conflicts, description.Continuous == true, description.Requires));
        }
        return new(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)), entries);
    }

    static readonly string[] Types = ["number", "toggle", "option", "color"];

    static string? Check(VocabularyParam param, JsonElement value) => param.Type switch
    {
        "number" when param.Min is null || param.Max is null => "number needs min and max",
        "number" => value.ValueKind == JsonValueKind.Number && value.GetDouble() >= param.Min && value.GetDouble() <= param.Max
            ? null
            : $"{value.GetRawText()} is not a number from {N(param.Min.Value)} to {N(param.Max.Value)}",
        "toggle" => value.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : $"{value.GetRawText()} is not true or false",
        "option" when param.Options is not { Count: > 0 } => "option needs options",
        "option" => value.ValueKind == JsonValueKind.String && param.Options.Contains(value.GetString()!)
            ? null
            : $"{value.GetRawText()} is not one of: {string.Join(", ", param.Options)}",
        "color" => value.ValueKind == JsonValueKind.String && Color().IsMatch(value.GetString()!) ? null : $"{value.GetRawText()} is not a color like #1A2B3C",
        _ => $"type \"{param.Type}\" is not one of: {string.Join(", ", Types)}",
    };

    public List<string> Validate(string? id, JsonElement? parameters, string path)
    {
        var entry = Find(id);
        if (entry is null)
            return [$"{path}/preset: \"{id}\" is not in {name}, use one of: {string.Join(", ", Ids)}"];
        if (parameters is not { } given || given.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return [];
        if (given.ValueKind != JsonValueKind.Object)
            return [$"{path}/params: must be an object"];
        var errors = new List<string>();
        foreach (var property in given.EnumerateObject())
            if (!entry.Params.TryGetValue(property.Name, out var param))
                errors.Add($"{path}/params/{property.Name}: {id} has no parameter \"{property.Name}\", use one of: {string.Join(", ", entry.Params.Keys)}");
            else if (Check(param, property.Value) is { } error)
                errors.Add($"{path}/params/{property.Name}: {error}");
        return errors;
    }

    public string Catalog(IEnumerable<string>? ids = null)
    {
        var chosen = ids is null ? entries : ids.Distinct().Select(Find).OfType<VocabularyEntry>();
        return string.Join("\n\n", chosen.Select(Section));
    }

    static string Section(VocabularyEntry e)
    {
        var lines = new List<string> { $"### {e.Id}" };
        if (e.Name is { } title) lines.Add($"Название: {title}");
        if (e.Heading is { } heading) lines.Add($"Шрифты: {heading} + {e.Body}");
        if (e.What is { } what) lines.Add($"Что: {what}");
        if (e.When is { } when) lines.Add($"Уместно: {when}");
        if (e.WhenNot is { } whenNot) lines.Add($"Неуместно: {whenNot}");
        if (e.How is { } how) lines.Add($"Органично: {how}");
        if (e.Text is { } text) lines.Add(text);
        if (e.Duration is { } duration) lines.Add($"По умолчанию: {N(duration)} с, кривая {e.Ease ?? "none"}");
        if (e.Params.Count > 0) lines.Add("Параметры: " + string.Join("; ", e.Params.Select(p => $"{p.Key} — {Describe(p.Value)}")));
        if (e.Example is { } example) lines.Add($"```js\n{example}\n```");
        return string.Join("\n", lines);
    }

    static string Describe(VocabularyParam p)
    {
        var what = p.Description is null ? "" : p.Description + ", ";
        return p.Type switch
        {
            "number" => $"{what}число от {N(p.Min!.Value)} до {N(p.Max!.Value)}, по умолчанию {p.Default.GetRawText()}",
            "toggle" => $"{what}true или false, по умолчанию {p.Default.GetRawText()}",
            "option" => $"{what}{string.Join(" | ", p.Options!)}, по умолчанию {p.Default.GetString()}",
            _ => $"{what}цвет #RRGGBB, по умолчанию {p.Default.GetString()}",
        };
    }

    public string Script(string kind)
    {
        var text = new StringBuilder();
        foreach (var e in entries.Where(e => e.Script is not null))
        {
            var defaults = JsonSerializer.Serialize(new { duration = e.Duration, ease = e.Ease ?? "none", @params = e.Params.ToDictionary(p => p.Key, p => p.Value.Default) });
            text.Append($"Creative.preset({JsonSerializer.Serialize(kind)}, {JsonSerializer.Serialize(e.Id)}, {defaults}, {e.Script!.TrimEnd(';')});\n");
        }
        return text.ToString();
    }

    static string N(double value) => value.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Color();
}
