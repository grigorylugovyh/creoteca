using System.Text.Json;

namespace Creoteca.Render.Dictionaries;

public sealed record FontFamily(string Dir, string Family, IReadOnlyList<int> Weights, string Kind, string Role);

public sealed record Vocabularies(Vocabulary Enter, Vocabulary Effects, Vocabulary Transitions, Vocabulary Devices, Vocabulary FontPairs, IReadOnlyList<FontFamily> Fonts)
{
    static readonly Lazy<Vocabularies> DefaultValue = new(() => Load(Path.Combine(AppContext.BaseDirectory, "dictionaries"), Path.Combine(AppContext.BaseDirectory, "fonts")));

    public static Vocabularies Default => DefaultValue.Value;

    public static Vocabularies Load(string root, string fonts)
    {
        var families = Directory.GetDirectories(fonts).Order(StringComparer.Ordinal).Select(LoadFont).ToList();
        var pairs = Vocabulary.Load(Path.Combine(root, "font-pairs"));
        foreach (var pair in pairs.Entries)
            foreach (var family in new[] { pair.Heading, pair.Body })
                if (!families.Any(f => f.Family == family))
                    throw new InvalidDataException($"font-pairs/{pair.Id}.json: font \"{family}\" is not in {fonts}");
        return new(
            Vocabulary.Load(Path.Combine(root, "enter")),
            Vocabulary.Load(Path.Combine(root, "effects")),
            Vocabulary.Load(Path.Combine(root, "transitions")),
            Vocabulary.Load(Path.Combine(root, "devices")),
            pairs,
            families);
    }

    static FontFamily LoadFont(string directory)
    {
        var file = Path.Combine(directory, "font.json");
        var dir = Path.GetFileName(directory);
        var font = JsonSerializer.Deserialize<FontFamily>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException($"{file}: empty");
        font = font with { Dir = dir };
        foreach (var weight in font.Weights)
            foreach (var subset in FontFaces.Subsets.Keys)
                if (!File.Exists(Path.Combine(directory, FontFaces.FileName(dir, subset, weight))))
                    throw new InvalidDataException($"{file}: {FontFaces.FileName(dir, subset, weight)} is missing");
        return font;
    }

    public string RuntimeScript() => Enter.Script("enter") + Effects.Script("effect") + Transitions.Script("transition");
}

public static class FontFaces
{
    public static readonly IReadOnlyDictionary<string, string> Subsets = new Dictionary<string, string>
    {
        ["latin"] = "U+0000-00FF, U+0131, U+0152-0153, U+02BB-02BC, U+02C6, U+02DA, U+02DC, U+0304, U+0308, U+0329, U+2000-206F, U+20AC, U+2122, U+2191, U+2193, U+2212, U+2215, U+FEFF, U+FFFD",
        ["latin-ext"] = "U+0100-02BA, U+02BD-02C5, U+02C7-02CC, U+02CE-02D7, U+02DD-02FF, U+0304, U+0308, U+0329, U+1D00-1DBF, U+1E00-1E9F, U+1EF2-1EFF, U+2020, U+20A0-20AB, U+20AD-20C0, U+2113, U+2C60-2C7F, U+A720-A7FF",
        ["cyrillic"] = "U+0301, U+0400-045F, U+0490-0491, U+04B0-04B1, U+2116",
    };

    public static string FileName(string dir, string subset, int weight) => $"{dir}-{subset}-{weight}-normal.woff2";

    public static string Css(IEnumerable<FontFamily> fonts) => string.Join("\n", fonts.SelectMany(f => f.Weights.SelectMany(w => Subsets.Select(s =>
        $"@font-face {{ font-family: \"{f.Family}\"; font-weight: {w}; font-display: block; src: url(\"fonts/{f.Dir}/{FileName(f.Dir, s.Key, w)}\") format(\"woff2\"); unicode-range: {s.Value}; }}"))));

    public static string Script(IEnumerable<FontFamily> fonts) =>
        $"(() => {{ const style = document.createElement('style'); style.textContent = {JsonSerializer.Serialize(Css(fonts))}; document.head.append(style); }})();\n";
}
