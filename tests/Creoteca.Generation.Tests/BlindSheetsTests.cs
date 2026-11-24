using System.Text.Json;
using Creoteca.Generation.Stages;
using Xunit;

namespace Creoteca.Generation.Tests;

public class BlindSheetsTests
{
    [Fact]
    public void SheetsAreShuffledUnderLettersAndTheKeyIsWrittenApart()
    {
        var source = Directory.CreateTempSubdirectory().FullName;
        var files = new[] { "a", "b", "c", "d" }.Select(n => Path.Combine(source, $"{n}.png")).ToList();
        foreach (var file in files)
            File.WriteAllText(file, Path.GetFileName(file));
        var output = Path.Combine(source, "blind");

        var key = BlindSheets.Make(files, output, 3);

        Assert.Equal(["A.png", "B.png", "C.png", "D.png"], Directory.GetFiles(output, "*.png").Select(Path.GetFileName).Order());
        Assert.Equal(files.Order(), key.Values.Order());
        foreach (var (letter, file) in key)
            Assert.Equal(File.ReadAllText(file), File.ReadAllText(Path.Combine(output, letter)));
        Assert.Equal(key, JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(output, BlindSheets.KeyFile))));
        Assert.Equal(key, BlindSheets.Make(files, Path.Combine(source, "again"), 3));
        Assert.NotEqual(files, key.OrderBy(k => k.Key).Select(k => k.Value));
    }
}
