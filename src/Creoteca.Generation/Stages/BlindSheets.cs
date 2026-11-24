using System.Text.Json;

namespace Creoteca.Generation.Stages;

public static class BlindSheets
{
    public const string KeyFile = "key.json";

    public static Dictionary<string, string> Make(IReadOnlyList<string> files, string output, int seed)
    {
        Directory.CreateDirectory(output);
        var random = new Random(seed);
        var shuffled = files.Select(Path.GetFullPath).OrderBy(_ => random.Next()).ToList();
        var key = new Dictionary<string, string>();
        for (var i = 0; i < shuffled.Count; i++)
        {
            var letter = $"{(char)('A' + i)}{Path.GetExtension(shuffled[i])}";
            File.Copy(shuffled[i], Path.Combine(output, letter), true);
            key[letter] = shuffled[i];
        }
        File.WriteAllText(Path.Combine(output, KeyFile), JsonSerializer.Serialize(key, new JsonSerializerOptions { WriteIndented = true }));
        return key;
    }
}
