using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render;
using Creoteca.Render.Encoding;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

var config = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
    .AddUserSecrets(typeof(Program).Assembly, optional: true)
    .AddEnvironmentVariables()
    .Build();

return args.FirstOrDefault() switch
{
    "render" when args.Length is 3 or 4 => await Render(args[1], args[2], args.Length > 3 ? args[3] : null),
    "models" => await Models(config),
    "ingest" when args.Length >= 2 => await Ingest(config, args[1], Option(args, "--model")),
    _ => Usage(),
};

static string? Option(string[] args, string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static string WorkspaceRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Creoteca.slnx")))
        dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}

static async Task<(OpenRouterOptions Options, Dictionary<string, string> StageModels, LlmClient Llm)> Connect(IConfiguration config)
{
    var options = config.GetSection("OpenRouter").Get<OpenRouterOptions>()!;
    var stageModels = config.GetSection("StageModels").Get<Dictionary<string, string>>()!;
    using var http = new HttpClient();
    var catalog = await ModelCatalog.LoadAsync(http, options.BaseUrl);
    ModelRegistry.Verify(options, stageModels, catalog);
    var apiKey = config["OPENROUTER_API_KEY"] ?? config["OpenRouter:ApiKey"]
        ?? throw new InvalidOperationException("Set OPENROUTER_API_KEY");
    return (options, stageModels, new LlmClient(OpenRouterChat.Create(options, apiKey), catalog));
}

static async Task<int> Ingest(IConfiguration config, string source, string? model)
{
    var root = WorkspaceRoot();
    var (_, stageModels, llm) = await Connect(config);
    var snapshot = Directory.Exists(source)
        ? SiteSnapshot.Load(source)
        : await SiteCapture.CaptureAsync(new Uri(source), Path.Combine(root, "fixtures", "sites"), UrlGuard.Default);
    Console.WriteLine($"snapshot {snapshot.Directory}: {snapshot.Assets.Count} assets, {snapshot.Warnings.Count} warnings");
    foreach (var warning in snapshot.Warnings)
        Console.WriteLine($"  {warning}");

    var runner = new StageRunner(llm, new RunStore(Path.Combine(root, "runs")));
    var result = await new IngestStage(runner, new PromptRegistry(Path.Combine(root, "prompts"))).RunAsync(snapshot, model ?? stageModels["Ingest"]);
    Console.WriteLine($"run {result.RunId}: {(result.Success ? "ok" : "failed")}, ${result.Cost:0.######}");
    if (result.Value is { } facts)
        Console.WriteLine($"  {facts.PageType} \"{facts.BrandName}\", {facts.Offers.Count} offers, {facts.Benefits.Count} benefits, product: {facts.Product?.Name ?? "-"} {facts.Product?.Price}, logo: {facts.LogoAssetId ?? "-"}, palette {facts.Colors.Background}/{facts.Colors.Text}/{facts.Colors.Accent}");
    foreach (var error in result.Errors)
        Console.WriteLine($"  {error}");
    return result.Success ? 0 : 4;
}

static int Usage()
{
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  creoteca render <document.json> <output-dir> [music-dir]");
    Console.Error.WriteLine("  creoteca models");
    Console.Error.WriteLine("  creoteca ingest <url | snapshot-dir> [--model id]");
    return 1;
}

static async Task<int> Render(string documentArg, string outputArg, string? musicArg)
{
    var documentPath = Path.GetFullPath(documentArg);
    var outputDir = Path.GetFullPath(outputArg);
    var musicDir = musicArg is null ? null : Path.GetFullPath(musicArg);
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
}

static async Task<int> Models(IConfiguration config)
{
    var options = config.GetSection("OpenRouter").Get<OpenRouterOptions>()!;
    var stageModels = config.GetSection("StageModels").Get<Dictionary<string, string>>()!;
    using var http = new HttpClient();
    var catalog = await ModelCatalog.LoadAsync(http, options.BaseUrl);
    ModelRegistry.Verify(options, stageModels, catalog);

    foreach (var model in options.Models)
    {
        var info = catalog.Get(model.Id);
        var stages = string.Join(", ", stageModels.Where(s => s.Value == model.Id).Select(s => s.Key));
        Console.WriteLine($"{model.Id,-32} {model.Tier,-6} in ${info.PromptPrice * 1_000_000:0.###}/M  out ${info.CompletionPrice * 1_000_000:0.###}/M  {stages}");
    }

    var apiKey = config["OPENROUTER_API_KEY"] ?? config["OpenRouter:ApiKey"];
    if (string.IsNullOrEmpty(apiKey))
    {
        Console.WriteLine("OPENROUTER_API_KEY is not set, skipping the test call");
        return 0;
    }

    var probeModel = stageModels["Ingest"];
    var llm = new LlmClient(OpenRouterChat.Create(options, apiKey), catalog);
    var reply = await llm.CompleteAsync([new ChatMessage(ChatRole.User, "Ответь одним словом: готово")], probeModel, null, 0);
    Console.WriteLine($"test call {probeModel}: \"{reply.Text.Trim()}\", {reply.InputTokens}+{reply.OutputTokens} tokens, ${reply.Cost:0.########} ({reply.CostSource}), {reply.Latency.TotalMilliseconds:0} ms");
    return 0;
}
