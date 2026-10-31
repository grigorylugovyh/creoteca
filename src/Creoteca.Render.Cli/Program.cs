using Creoteca.Render;
using Creoteca.Render.Encoding;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

if (args.Length is < 2 or > 3)
{
    Console.Error.WriteLine("Usage: Creoteca.Render.Cli <document.json> <output-dir> [music-dir]");
    return 1;
}

var documentPath = Path.GetFullPath(args[0]);
var outputDir = Path.GetFullPath(args[1]);
var musicDir = args.Length > 2 ? Path.GetFullPath(args[2]) : null;
var json = File.ReadAllText(documentPath);
var profiles = PlatformProfiles.Default;
var plan = RenderTargets.Resolve(SceneDocument.Parse(json).Targets, profiles);

foreach (var skipped in plan.Skipped)
    Console.WriteLine($"skipped {skipped.Platform}-{skipped.Format}-{skipped.Duration}s: {skipped.Reason}");

try
{
    var failed = false;
    foreach (var target in plan.Targets)
    {
        var output = Path.Combine(outputDir, target.FileName);
        var started = DateTime.UtcNow;
        await SceneRenderer.RenderAsync(json, Path.GetDirectoryName(documentPath)!, target, output, musicDir);
        var info = await MediaProbe.ProbeAsync(output);
        var problems = MediaCheck.Check(info, target, profiles.Get(target.Platform));
        Console.WriteLine($"{output}: {info.VideoCodec} {info.PixelFormat} {info.Width}x{info.Height} {info.Fps} fps {info.Duration:0.00} s, audio {info.AudioCodec}, {info.SizeBytes / 1024} KB, rendered in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
        foreach (var problem in problems)
            Console.WriteLine($"  profile check failed: {problem}");
        failed |= problems.Count > 0;
    }
    return failed ? 3 : 0;
}
catch (InvalidDocumentException e)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}
