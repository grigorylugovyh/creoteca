using System.Text;
using System.Text.Json;
using Creoteca.Generation.Runs;
using Creoteca.Render.Dictionaries;

namespace Creoteca.Generation.Stages;

public static class Directing
{
    public const string Accent = "accent";
    public const int RecentVideos = 2;
    public const string Price = "price";
    public const string OldPrice = "old-price";

    public static Dictionary<string, string> Choose(Vocabularies vocabularies, int seed, IReadOnlyList<IReadOnlyDictionary<string, string>> recent, IReadOnlySet<string>? known = null)
    {
        var random = new Random(seed);
        var choice = new Dictionary<string, string>();
        var options = vocabularies.Axes.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => (a.Key, Ids: a.Value.Ids.ToList()))
            .Append((Accent, SceneDirectionStage.Devices(vocabularies).Ids.ToList()));
        foreach (var (axis, ids) in options)
        {
            var used = recent.Select(r => r.GetValueOrDefault(axis)).OfType<string>().ToHashSet();
            var allowed = ids.Where(id => !Conflicts(vocabularies, axis, id, choice) && Fits(vocabularies, axis, id, known)).ToList();
            if (allowed.Count == 0)
                allowed = ids;
            var fresh = allowed.Where(id => !used.Contains(id)).ToList();
            var pool = fresh.Count > 0 ? fresh : allowed;
            choice[axis] = pool[random.Next(pool.Count)];
        }
        return choice;
    }

    static bool Fits(Vocabularies vocabularies, string axis, string id, IReadOnlySet<string>? known) =>
        ((axis == Accent ? vocabularies.Devices.Find(id) : vocabularies.Axes.GetValueOrDefault(axis)?.Find(id))?.Requires ?? []).All(r => known?.Contains(r) == true);

    static bool Conflicts(Vocabularies vocabularies, string axis, string id, IReadOnlyDictionary<string, string> chosen)
    {
        if (!vocabularies.Axes.TryGetValue(axis, out var variants))
            return false;
        var own = variants.Find(id)?.Conflicts ?? [];
        return chosen.Any(c => own.Contains($"{c.Key}/{c.Value}")
            || vocabularies.Axes.TryGetValue(c.Key, out var other) && (other.Find(c.Value)?.Conflicts ?? []).Contains($"{axis}/{id}"));
    }

    public static List<IReadOnlyDictionary<string, string>> Recent(RunStore runs, int count = RecentVideos) =>
        [.. runs.List()
            .Where(r => r.Stage == SceneDirectionStage.StageName)
            .Reverse()
            .Select(r => Axes(Path.Combine(runs.Root, r.RunId, "input.json")))
            .OfType<IReadOnlyDictionary<string, string>>()
            .Take(count)];

    static IReadOnlyDictionary<string, string>? Axes(string input)
    {
        if (!File.Exists(input))
            return null;
        using var json = JsonDocument.Parse(File.ReadAllText(input));
        return json.RootElement.TryGetProperty("axes", out var axes) && axes.ValueKind == JsonValueKind.Object
            ? axes.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).ToDictionary(p => p.Name, p => p.Value.GetString()!)
            : null;
    }

    public static string Describe(Vocabularies vocabularies, IReadOnlyDictionary<string, string> choice)
    {
        var text = new StringBuilder();
        foreach (var (axis, variant) in choice.Where(c => c.Key != Accent).OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            var name = vocabularies.AxisNames.Find(axis);
            var entry = vocabularies.Axes[axis].Find(variant);
            text.AppendLine($"- {name?.Name} ({name?.What}): {variant} — {entry?.What}{(entry?.How is { } how ? $". Как: {how}" : "")}");
        }
        if (choice.TryGetValue(Accent, out var device))
        {
            var entry = vocabularies.Devices.Find(device);
            text.AppendLine($"- Акцентный приём: {device} — {entry?.What}. Возьми его в devices и покажи в ключевой сцене.");
        }
        return text.ToString().TrimEnd();
    }
}
