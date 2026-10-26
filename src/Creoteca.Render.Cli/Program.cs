using Creoteca.Render;
using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;
using Creoteca.Render.Model;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: Creoteca.Render.Cli <document.json> <output-dir>");
    return 1;
}

var documentPath = Path.GetFullPath(args[0]);
var outputDir = Path.GetFullPath(args[1]);
var json = File.ReadAllText(documentPath);
var doc = SceneDocument.Parse(json);
var sizes = new Dictionary<string, (int Width, int Height)> { ["1x1"] = (1080, 1080), ["9x16"] = (1080, 1920) };
var platforms = doc.Targets.Platforms.Count > 0 ? doc.Targets.Platforms.Select(p => p + "-").ToList() : [""];

try
{
    foreach (var platform in platforms)
    foreach (var format in doc.Targets.Formats)
    foreach (var duration in doc.Targets.Durations)
    {
        var (width, height) = sizes[format];
        var target = new RenderTarget(format, width, height, 30, duration);
        var output = Path.Combine(outputDir, $"{platform}{format}-{duration}s.mp4");
        var started = DateTime.UtcNow;
        await SceneRenderer.RenderAsync(json, Path.GetDirectoryName(documentPath)!, target, output);
        var info = await MediaProbe.ProbeAsync(output);
        Console.WriteLine($"{output}: {info.VideoCodec} {info.PixelFormat} {info.Width}x{info.Height} {info.Fps} fps {info.Duration:0.00} s, audio {info.AudioCodec}, {info.SizeBytes / 1024} KB, rendered in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
    }
}
catch (InvalidDocumentException e)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

return 0;
