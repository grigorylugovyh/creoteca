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
using Creoteca.Render.Validation;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

var config = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
    .AddUserSecrets(typeof(Program).Assembly, optional: true)
    .AddEnvironmentVariables()
    .Build();

return args.FirstOrDefault() switch
{
    "render" when args.Length >= 3 && Path.GetFileName(args[1]) == SceneProject.FileName => await RenderScenes(args[1], args[2], args.Length > 3 && !args[3].StartsWith("--") ? args[3] : "vk", Option(args, "--format") ?? "1x1", int.Parse(Option(args, "--duration") ?? "15")),
    "render" when args.Length >= 3 => await Render(args[1], args[2], args.Length > 3 && !args[3].StartsWith("--") ? args[3] : null, Option(args, "--format")),
    "scenes" when args.Length >= 2 => await Scenes(config, args, args[1]),
    "blind" when args.Length >= 3 => Blind(args[1], [.. args.Skip(2).TakeWhile(a => !a.StartsWith("--"))], int.Parse(Option(args, "--seed") ?? Random.Shared.Next().ToString())),
    "graphics" when args.Length >= 2 => await Graphics(config, args[1], Option(args, "--model"), Option(args, "--reasoning") ?? "low", Option(args, "--platform") ?? "vk"),
    "sheet" when args.Length >= 2 => await Sheet(args[1], Option(args, "--platform") ?? "vk", Option(args, "--format"), Option(args, "--strip"), Option(args, "--crop")),
    "models" => await Models(config),
    "timeline" when args.Length >= 2 => TimelineCommand(args[1]),
    "script" when args.Length >= 2 && CodeScript(args[1], Option(args, "--concept")) is { } concept => ScriptFromTimeline(args[1], concept, int.Parse(Option(args, "--hook") ?? "1") - 1),
    "plan" when args.Length >= 2 => await Plan(args[1], Option(args, "--platform"), Option(args, "--format")),
    "lint-corpus" => await LintCorpusCommand(Option(args, "--since")),
    "attempts" => Attempts(Option(args, "--since")),
    "ingest" when args.Length >= 2 => await Ingest(config, args[1], Option(args, "--model"), Materials(args)),
    "generate" when args.Length >= 2 => await Generate(config, args),
    "brief" or "concepts" or "script" or "review" or "scene-plan" or "illustrate" or "compose" or "direct" when args.Length >= 2 => await Creative(config, args, args[0], args[1], Option(args, "--model"), Option(args, "--concept"), Option(args, "--duration")),
    _ => Usage(),
};

static string Scores(string name, string runId, ArtReview? review) =>
    review is null
        ? $"{name} {runId}: failed"
        : $"{name} {runId}: {review.Overall:0.0} (harmony {review.Harmony.Score}, flow {review.Flow.Score}, devices {review.Devices.Score}, composition {review.Composition.Score}, readability {review.Readability.Score}, density {review.Density?.Score}, distinctness {review.Distinctness?.Score}, tone {review.Tone?.Score}, signature {review.Signature?.Status})" + string.Concat(review.Fixes.Select(f => $"\n  {f.Target}: {f.Problem} → {f.Fix}"));

static HashSet<string> Known(Brief brief, SiteFacts facts)
{
    var known = new HashSet<string>();
    if (brief.OfferPrice is not null)
        known.Add(Directing.Price);
    if (facts.Prices.Any(p => p.OldValue is not null) || facts.Product?.OldPrice is not null)
        known.Add(Directing.OldPrice);
    return known;
}

static Concept? CodeScript(string conceptsRun, string? conceptArg)
{
    var runs = new RunStore(Path.Combine(WorkspaceRoot(), "runs"));
    var concept = runs.LoadOutput<ConceptSet>(conceptsRun).Concepts[int.Parse(conceptArg ?? "1") - 1];
    return concept.Visuals is null ? null : concept;
}

static int ScriptFromTimeline(string conceptsRun, Concept concept, int hook)
{
    var runs = new RunStore(Path.Combine(WorkspaceRoot(), "runs"));
    var brief = runs.LoadInput<Brief>(conceptsRun, "brief");
    var timeline = Timeline.Build(brief, AdFormats.Default.Single(f => f.Id == concept.Format));
    var (script, lined) = ScriptStage.FromTimeline(brief, concept, timeline, hook);
    var duration = timeline.Fits30 ? 2 * AdFormats.ShortSeconds : AdFormats.ShortSeconds;
    var run = runs.Start(ScriptStage.StageName, "timeline", 0, "code", 0, new { sourceRun = conceptsRun, facts = runs.LoadInput<SiteFacts>(conceptsRun, "facts"), brief, concept = lined, targetDuration = duration, hook });
    run.Complete(true, script);
    Console.WriteLine($"run {run.Record.RunId}: ok, без модели, {concept.Format}, {(timeline.Fits30 ? "15 и 30 с" : $"только 15 с — нет доводов для {string.Join(", ", timeline.Missing30.Select(m => $"«{m}»"))}")}");
    foreach (var (step, line) in script.Steps.Zip(lined.Lines!))
        Console.WriteLine($"  {step.Id} {step.Goal}{(line.Short ? "" : " (только 30 с)")}: {step.ScreenText} — {step.VisualIdea}");
    return 0;
}

static int TimelineCommand(string briefRun)
{
    var runs = new RunStore(Path.Combine(WorkspaceRoot(), "runs"));
    var brief = runs.LoadOutput<Brief>(briefRun);
    Console.WriteLine(Timeline.Report(brief, Timeline.BuildAll(brief, AdFormats.Default)));
    return 0;
}

static int Attempts(string? since)
{
    var runs = new RunStore(Path.Combine(WorkspaceRoot(), "runs")).List().Where(r => since is null || string.CompareOrdinal(r.RunId, since) >= 0);
    Console.Write(AttemptReport.Summary(runs));
    return 0;
}

static async Task<int> LintCorpusCommand(string? since)
{
    var compositions = Directory.GetDirectories(Path.Combine(WorkspaceRoot(), "runs"), "*-composition-*")
        .Where(d => since is null || string.CompareOrdinal(Path.GetFileName(d), since) >= 0)
        .Where(d => File.Exists(Path.Combine(d, "project", "composition.json")))
        .Order()
        .Select(d => (Path.Combine(d, "project", "composition.json"), JsonDocument.Parse(File.ReadAllText(Path.Combine(d, "input.json"))).RootElement.GetProperty("target").GetProperty("platform").GetString() ?? "vk"))
        .ToList();
    Console.WriteLine(LintCorpus.Summary(await LintCorpus.LintAsync(compositions, PlatformProfiles.Default)));
    return 0;
}

static async Task<int> Sheet(string compositionArg, string platform, string? format, string? strip, string? crop)
{
    var path = Path.GetFullPath(compositionArg);
    var project = Path.GetDirectoryName(path)!;
    var composition = Composition.Parse(File.ReadAllText(path));
    var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([platform], [format ?? composition.Format], [composition.Duration]), PlatformProfiles.Default).Targets.Single();
    var adaptive = AdaptiveComposition.Exists(project);
    if (adaptive)
        composition = (await AdaptiveComposition.ForFormatAsync(project, target)).Composition;
    double[] times;
    if (strip?.Split(':') is [var from, var to])
    {
        var (start, end) = (double.Parse(from, System.Globalization.CultureInfo.InvariantCulture), double.Parse(to, System.Globalization.CultureInfo.InvariantCulture));
        times = [.. Enumerable.Range(0, (int)Math.Round((end - start) * target.Fps) + 1).Select(i => start + (double)i / target.Fps)];
    }
    else
        times = PlanWireframe.Times(target, adaptive ? AdaptiveComposition.Load(project).Direction.Storyboard : null);
    var region = crop?.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is [var x, var y, var w, var h]
        ? new Creoteca.Render.Capture.Rect(x, y, w, h)
        : null;
    await using var session = await Creoteca.Render.Capture.PlayerSession.OpenCompositionAsync(composition, project, target);
    var cell = region is null ? (target.Width >= target.Height ? 360 : 270) : (int)Math.Min(region.Width, 480);
    var file = Path.Combine(project, $"sheet-{target.Format}.png");
    File.WriteAllBytes(file, await session.ContactSheetAsync(times, columns: 4, cellWidth: cell, crop: region));
    Console.WriteLine($"{times.Length} frames {file}");
    return 0;
}

static async Task<int> Plan(string directionRun, string? platform, string? format = null)
{
    var runs = new RunStore(Path.Combine(WorkspaceRoot(), "runs"));
    var direction = runs.LoadOutput<CreativeDirection>(directionRun);
    Console.WriteLine(DirectionStage.ShotList(direction, runs.LoadInput<VideoScript>(directionRun, "script")));
    foreach (var note in runs.Load(directionRun).Attempts.LastOrDefault()?.Errors.Where(e => e.StartsWith("note: ")) ?? [])
        Console.WriteLine(note);
    var input = JsonDocument.Parse(File.ReadAllText(Path.Combine(runs.Root, directionRun, "input.json"))).RootElement;
    platform ??= input.TryGetProperty("target", out var saved) && saved.ValueKind == JsonValueKind.Object ? saved.GetProperty("platform").GetString() : "vk";
    var adaptive = direction.Layout is { Length: > 0 };
    var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([platform!], [adaptive && format is not null ? format : runs.LoadInput<string>(directionRun, "format")], [runs.LoadInput<int>(directionRun, "duration")]), PlatformProfiles.Default).Targets.Single();
    if (adaptive)
    {
        foreach (var frame in format is null ? DirectionStage.Formats(target) : [target])
        {
            var placed = (await AdaptivePlan.SolveAsync(direction, frame, Path.GetTempPath())).Placed;
            foreach (var error in PlanGeometry.Check(placed.Elements!, frame, frame.Duration))
                Console.WriteLine($"[{frame.Format}] {error}");
            var sheetFile = Path.Combine(runs.Root, directionRun, $"wireframe-{frame.Format}.png");
            File.WriteAllBytes(sheetFile, await PlanWireframe.SheetAsync(placed, runs.LoadInput<SiteFacts>(directionRun, "facts"), frame, Path.Combine(runs.Root, directionRun, $"wireframe-{frame.Format}")));
            Console.WriteLine($"wireframe {frame.Format} {sheetFile}");
        }
        return 0;
    }
    return 0;
}

static string? Option(string[] args, string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static string? Materials(string[] args) => Option(args, "--materials") is { } path ? File.ReadAllText(path) : null;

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
    var apiKey = config[options.ApiKeyVariable] ?? config["OpenRouter:ApiKey"]
        ?? throw new InvalidOperationException($"Set {options.ApiKeyVariable}");
    return (options, stageModels, new LlmClient(OpenRouterChat.Create(options, apiKey), catalog));
}

static async Task<int> Creative(IConfiguration config, string[] args, string stage, string sourceRun, string? model, string? conceptArg, string? durationArg)
{
    var root = WorkspaceRoot();
    var (_, stageModels, llm) = await Connect(config);
    var runs = new RunStore(Path.Combine(root, "runs"));
    var runner = new StageRunner(llm, runs);
    var prompts = new PromptRegistry(Path.Combine(root, "prompts"));

    (bool Success, string RunId, decimal Cost, IReadOnlyList<string> Errors, object? Value) result;
    switch (stage)
    {
        case "brief":
        {
            var r = await new BriefStage(runner, prompts).RunAsync(runs.LoadOutput<SiteFacts>(sourceRun), sourceRun, model ?? stageModels[BriefStage.StageName], segment: Option(args, "--segment"), judgeModel: stageModels.GetValueOrDefault(ClaimCheck.StageName));
            foreach (var note in r.Warnings ?? [])
                Console.WriteLine($"note: {note}");
            result = (r.Success, r.RunId, r.Cost, r.Errors, r.Value);
            break;
        }
        case "concepts":
        {
            var facts = runs.LoadInput<SiteFacts>(sourceRun, "facts");
            var r = await new ConceptsStage(runner, prompts).RunAsync(facts, runs.LoadOutput<Brief>(sourceRun), sourceRun, model ?? stageModels[ConceptsStage.StageName], judgeModel: stageModels.GetValueOrDefault(ClaimCheck.StageName));
            var brief = runs.LoadOutput<Brief>(sourceRun);
            if (brief.Arguments is { Count: > 0 })
                Console.WriteLine(Timeline.Report(brief, Timeline.BuildAll(brief, AdFormats.Default)));
            foreach (var (c, i) in (r.Value?.Concepts ?? []).Select((c, i) => (c, i)))
                if (brief.Arguments is { Count: > 0 } && AdFormats.Default.FirstOrDefault(f => f.Id == c.Format) is { } format && Timeline.Build(brief, format) is var t)
                    Console.WriteLine($"concept {i + 1} «{c.Title}», {c.Format}: {(t.Fits30 ? "15 и 30 с" : $"только 15 с — нет доводов для {string.Join(", ", t.Missing30.Select(m => $"«{m}»"))}")}");
            result = (r.Success, r.RunId, r.Cost, r.Errors, r.Value);
            break;
        }
        case "review":
        {
            var r = await new ReviewStage(runner, prompts).RunAsync(runs.LoadInput<Brief>(sourceRun, "brief"), runs.LoadOutput<VideoScript>(sourceRun), sourceRun, model ?? stageModels[ReviewStage.StageName]);
            result = (r.Success, r.RunId, r.Cost, r.Errors, r.Value);
            break;
        }
        case "scene-plan":
        {
            var script = runs.LoadOutput<VideoScript>(sourceRun);
            var duration = runs.LoadInput<int>(sourceRun, "targetDuration");
            var targets = new Creoteca.Render.Model.Targets(
                [.. (Option(args, "--platforms") ?? "yandex-direct,vk").Split(',')],
                [.. (Option(args, "--formats") ?? "1x1,9x16").Split(',')],
                [.. (durationArg ?? duration.ToString()).Split(',').Select(int.Parse)]);
            var r = await new ScenePlanStage(runner, prompts).RunAsync(
                runs.LoadInput<SiteFacts>(sourceRun, "facts"), runs.LoadInput<Brief>(sourceRun, "brief"), script, targets, sourceRun, model ?? stageModels[ScenePlanStage.StageName]);
            result = (r.Success, r.RunId, r.Cost, r.Errors, r.Value is null ? null : new { r.Value.ProjectDirectory, r.Value.FreeformNotes });
            break;
        }
        case "direct":
        {
            var concept = runs.LoadInput<Concept>(sourceRun, "concept");
            var format = Option(args, "--format") ?? "1x1";
            var duration = int.Parse(durationArg ?? runs.LoadInput<int>(sourceRun, "targetDuration").ToString());
            var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([Option(args, "--platform") ?? "vk"], [format], [duration]), PlatformProfiles.Default).Targets.Single();
            var r = await new DirectionStage(runner, prompts).RunAsync(
                runs.LoadInput<SiteFacts>(sourceRun, "facts"), runs.LoadInput<Brief>(sourceRun, "brief"), runs.LoadOutput<VideoScript>(sourceRun), format, sourceRun, model ?? stageModels[DirectionStage.StageName],
                duration: duration, wishes: Option(args, "--wishes"), hero: concept.Hero, adFormat: concept.Format, target: target, judgeModel: stageModels.GetValueOrDefault(ClaimCheck.StageName), reviewModel: args.Contains("--no-review") ? null : stageModels[ArtReviewStage.StageName]);
            foreach (var warning in r.Warnings ?? [])
                Console.WriteLine($"note: {warning}");
            result = (r.Success, r.RunId, r.Cost, r.Errors, r.Value);
            break;
        }
        case "compose":
        {
            var fromDirection = runs.Load(sourceRun).Stage == DirectionStage.StageName;
            var scriptRun = fromDirection ? runs.LoadInput<string>(sourceRun, "sourceRun") : sourceRun;
            var script = fromDirection ? runs.LoadInput<VideoScript>(sourceRun, "script") : runs.LoadOutput<VideoScript>(sourceRun);
            var direction = fromDirection ? runs.LoadOutput<CreativeDirection>(sourceRun) : null;
            var facts = runs.LoadInput<SiteFacts>(sourceRun, "facts");
            var brief = runs.LoadInput<Brief>(sourceRun, "brief");
            var duration = int.Parse(durationArg ?? runs.LoadInput<int>(scriptRun, "targetDuration").ToString());
            var format = fromDirection ? runs.LoadInput<string>(sourceRun, "format") : Option(args, "--format") ?? "1x1";
            var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([Option(args, "--platform") ?? "vk"], [format], [duration]), PlatformProfiles.Default).Targets.Single();
            var composer = new CompositionStage(runner, prompts);
            var composeModel = model ?? stageModels[CompositionStage.StageName];
            var reasoning = Option(args, "--reasoning") ?? "low";
            if (args.Contains("--no-review"))
            {
                var r = await composer.RunAsync(facts, brief, script, target, sourceRun, composeModel, direction: direction, reasoningEffort: reasoning == "default" ? null : reasoning);
                result = (r.Success, r.RunId, r.Cost, r.Errors, r.Value is null ? null : new { r.Value.ProjectDirectory });
                break;
            }
            var reviewModel = Option(args, "--review-model") ?? stageModels[ArtReviewStage.StageName];
            var loop = await new CompositionLoop(composer, new ArtReviewStage(runner, prompts)).RunAsync(facts, brief, script, target, sourceRun, composeModel, reviewModel, direction,
                reasoning == "default" ? null : reasoning, Console.WriteLine);
            foreach (var round in loop.Rounds)
                Console.WriteLine(Scores("review of", round.RunId, round.Review));
            result = (loop.Best.Success, loop.Best.RunId, loop.Cost, loop.Best.Errors, loop.Best.Value is null ? null : new { loop.Best.Value.ProjectDirectory, Review = loop.Review?.Overall, loop.Best.Warnings });
            break;
        }
        case "illustrate":
        {
            var plan = runs.LoadOutput<ScenePlan>(sourceRun);
            var script = runs.LoadInput<VideoScript>(sourceRun, "script");
            var palette = runs.LoadInput<SiteFacts>(sourceRun, "facts").Colors;
            var used = Creoteca.Render.Model.SceneDocument.Parse(plan.DocumentJson).Assets.Select(a => a.Id).ToHashSet();
            var success = true;
            decimal cost = 0;
            var errors = new List<string>();
            string lastRun = sourceRun;
            foreach (var step in script.Steps.Where(s => s.Illustration is not null && used.Contains($"illustration-{s.Id}")))
            {
                var r = await new IllustrationStage(runner, prompts).RunAsync(plan, step, palette, sourceRun, model ?? stageModels[IllustrationStage.StageName]);
                Console.WriteLine($"  {step.Id}: run {r.RunId} {(r.Success ? "ok" : "failed")}, {llm.Catalog.Currency}{r.Cost:0.######}, removed: {string.Join(", ", r.Value?.Removed ?? [])}");
                success &= r.Success;
                cost += r.Cost;
                errors.AddRange(r.Errors);
                lastRun = r.RunId;
            }
            result = (success, lastRun, cost, errors, null);
            break;
        }
        default:
        {
            var concepts = runs.LoadOutput<ConceptSet>(sourceRun).Concepts;
            var concept = concepts[int.Parse(conceptArg ?? "1") - 1];
            var r = await new ScriptStage(runner, prompts).RunAsync(
                runs.LoadInput<SiteFacts>(sourceRun, "facts"),
                runs.LoadInput<Brief>(sourceRun, "brief"),
                concept,
                int.Parse(durationArg ?? "15"),
                sourceRun,
                model ?? stageModels[ScriptStage.StageName],
                wishes: Option(args, "--wishes"),
                judgeModel: stageModels.GetValueOrDefault(ClaimCheck.StageName));
            result = (r.Success, r.RunId, r.Cost, r.Errors, r.Value);
            break;
        }
    }

    var record = runs.Load(result.RunId);
    Console.WriteLine($"run {result.RunId}: {(result.Success ? "ok" : "failed")}, {record.Attempts.Count} attempt(s), {llm.Catalog.Currency}{result.Cost:0.######}, {record.Attempts.Sum(a => a.LatencyMs) / 1000.0:0.0} s");
    foreach (var error in result.Errors)
        Console.WriteLine($"  {error}");
    if (result.Value is not null)
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result.Value, PromptJson.Options));
    return result.Success ? 0 : 4;
}

static async Task<int> Generate(IConfiguration config, string[] args)
{
    var root = WorkspaceRoot();
    var (_, stageModels, llm) = await Connect(config);
    var source = args[1];
    var snapshot = Directory.Exists(source)
        ? SiteSnapshot.Load(source)
        : await SiteCapture.CaptureAsync(new Uri(source), Path.Combine(root, "fixtures", "sites"), UrlGuard.Default);
    Console.WriteLine($"snapshot {snapshot.Directory}: {snapshot.Assets.Count} assets");

    var targets = new Creoteca.Render.Model.Targets(
        [.. (Option(args, "--platforms") ?? "yandex-direct,vk").Split(',')],
        [.. (Option(args, "--formats") ?? "1x1,9x16").Split(',')],
        [.. (Option(args, "--duration") ?? "15").Split(',').Select(int.Parse)]);
    var overrides = (Option(args, "--models") ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(pair => pair[0], pair => pair[1]);

    var started = DateTime.UtcNow;
    var pipeline = new Pipeline(new StageRunner(llm, new RunStore(Path.Combine(root, "runs"))), new PromptRegistry(Path.Combine(root, "prompts")), stageModels);
    var result = await pipeline.RunAsync(snapshot, new PipelineRequest(int.Parse(Option(args, "--concept") ?? "1"), targets, overrides, Materials(args)), stage =>
        Console.WriteLine($"  {stage.Stage,-12} {(stage.Success ? "ok" : "FAILED"),-6} {stage.Attempts} attempt(s) {stage.LatencyMs / 1000.0,6:0.0} s  {llm.Catalog.Currency}{stage.Cost:0.0000}  {stage.Model}  {stage.RunId}"));
    Console.WriteLine($"{(result.Success ? "ok" : "failed")}: {llm.Catalog.Currency}{result.TotalCost:0.0000}, {(DateTime.UtcNow - started).TotalSeconds:0} s, project {result.ProjectDirectory}");
    foreach (var error in result.Errors)
        Console.WriteLine($"  {error}");

    if (result.Success && args.Contains("--render"))
        return await Render(Path.Combine(result.ProjectDirectory!, "document.json"), Path.Combine(result.ProjectDirectory!, "render"), null);
    return result.Success ? 0 : 4;
}

static async Task<int> Ingest(IConfiguration config, string source, string? model, string? materials)
{
    var root = WorkspaceRoot();
    var (_, stageModels, llm) = await Connect(config);
    SiteSnapshot snapshot;
    try
    {
        snapshot = Directory.Exists(source)
            ? SiteSnapshot.Load(source)
            : await SiteCapture.CaptureAsync(new Uri(source), Path.Combine(root, "fixtures", "sites"), UrlGuard.Default);
    }
    catch (UnusablePageException e)
    {
        Console.Error.WriteLine(e.Message);
        return 4;
    }
    Console.WriteLine($"snapshot {snapshot.Directory}: {snapshot.Assets.Count} assets, {snapshot.Warnings.Count} warnings");
    foreach (var warning in snapshot.Warnings)
        Console.WriteLine($"  {warning}");

    var runner = new StageRunner(llm, new RunStore(Path.Combine(root, "runs")));
    var prompts = new PromptRegistry(Path.Combine(root, "prompts"));
    var review = await new AssetReviewStage(runner, prompts).RunAsync(snapshot, stageModels[AssetReviewStage.StageName]);
    Console.WriteLine($"assets {(review.RunId.Length > 0 ? $"run {review.RunId}" : "screened")}: {(review.Success ? "ok" : "failed")}, {llm.Catalog.Currency}{review.Cost:0.######}");
    foreach (var error in review.Errors)
        Console.WriteLine($"  {error}");
    if (review.Value is not { } reviewed)
        return 4;
    reviewed.Save();
    Console.WriteLine($"  kept {reviewed.Assets.Count}, rejected {reviewed.Rejected.Count}");
    foreach (var asset in reviewed.Assets.Where(a => a.Description is not null))
        Console.WriteLine($"  + {asset.Id}{(asset.Risk is null ? "" : $" [{asset.Risk}]")}: {asset.Description}");
    foreach (var rejected in reviewed.Rejected)
        Console.WriteLine($"  - {rejected.Id}: {rejected.Reason}");
    snapshot = reviewed;

    var result = await new IngestStage(runner, prompts).RunAsync(snapshot, model ?? stageModels["Ingest"], materials: materials);
    Console.WriteLine($"run {result.RunId}: {(result.Success ? "ok" : "failed")}, {llm.Catalog.Currency}{result.Cost:0.######}");
    if (result.Value is { } facts)
    {
        foreach (var segment in facts.Segments ?? [])
            Console.WriteLine($"  {segment.Id}{(segment == BriefStage.Segment(facts, null) ? " (recommended)" : "")}: {segment.Who} — {segment.Situation} — level {segment.Level}: {segment.Proof}{(segment.EntryPrice is { } price ? $" — from {price}" : "")}");
        Console.WriteLine($"  {facts.PageType} \"{facts.BrandName}\", {facts.Offers.Count} offers, {facts.Benefits.Count} benefits, product: {facts.Product?.Name ?? "-"} {facts.Product?.Price}, logo: {facts.LogoAssetId ?? "-"}, palette {facts.Colors.Background}/{facts.Colors.Text}/{facts.Colors.Accent}");
    }
    foreach (var error in result.Errors)
        Console.WriteLine($"  {error}");
    return result.Success ? 0 : 4;
}

static int Usage()
{
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  creoteca render <document.json> <output-dir> [music-dir]");
    Console.Error.WriteLine("  creoteca render <composition.json> <output-dir> [platform]");
    Console.Error.WriteLine("  creoteca render <scenes.json> <output-dir> [platform] [--format 1x1] [--duration 15]");
    Console.Error.WriteLine("  creoteca scenes <script-run> [--platform vk] [--wishes text] [--model id] [--reasoning none|low|high|default] [--plan scene-direction-run] [--seed n] [--like scene-direction-run] [--review] [--render] [--duration 15,30]");
    Console.Error.WriteLine("  creoteca blind <out-dir> <sheet.png>... [--seed n]");
    Console.Error.WriteLine("  creoteca graphics <scenes.json> [--model id] [--reasoning none|low|high|default] [--platform vk]");
    Console.Error.WriteLine("  creoteca sheet <composition.json> [--platform vk] [--format 9x16] [--strip 2:3] [--crop x,y,w,h]");
    Console.Error.WriteLine("  creoteca models");
    Console.Error.WriteLine("  creoteca ingest <url | snapshot-dir> [--materials file] [--model id]");
    Console.Error.WriteLine("  creoteca brief <ingest-run> [--segment segment-N] [--model id]");
    Console.Error.WriteLine("  creoteca timeline <brief-run>");
    Console.Error.WriteLine("  creoteca concepts <brief-run> [--model id]");
    Console.Error.WriteLine("  creoteca script <concepts-run> [--concept 1..3] [--hook 1..3] [--duration 15] [--wishes text] [--model id]");
    Console.Error.WriteLine("  creoteca scene-plan <script-run> [--platforms yandex-direct,vk] [--formats 1x1,9x16] [--duration 15,30] [--model id]");
    Console.Error.WriteLine("  creoteca review <script-run> [--model id]");
    Console.Error.WriteLine("  creoteca illustrate <scene-plan-run> [--model id]");
    Console.Error.WriteLine("  creoteca direct <script-run> [--platform vk] [--format 1x1] [--no-review] [--wishes text] [--model id]");
    Console.Error.WriteLine("  creoteca plan <direction-run>");
    Console.Error.WriteLine("  creoteca lint-corpus [--since 20261101]");
    Console.Error.WriteLine("  creoteca compose <direction-run | script-run> [--platform vk] [--duration 15] [--model id] [--review-model id] [--reasoning none|low|medium|default] [--no-review]");
    Console.Error.WriteLine("  creoteca generate <url | snapshot-dir> [--concept 1..3] [--platforms ...] [--formats ...] [--duration 15,30] [--materials file] [--models Stage=id,...] [--render]");
    return 1;
}

static async Task<int> Render(string documentArg, string outputArg, string? musicArg, string? format = null)
{
    if (Path.GetFileName(documentArg) == "composition.json")
        return await RenderComposition(documentArg, outputArg, musicArg ?? "vk", format);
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

static string Decisions(RunStore runs, string planRun)
{
    var input = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(runs.Root, planRun, "input.json")));
    var axes = input?["axes"]?.Deserialize<Dictionary<string, string>>();
    return axes is null ? "" : $"\nРешения режиссуры:\n{Directing.Describe(Creoteca.Render.Dictionaries.Vocabularies.Default, axes)}";
}

static int Blind(string output, string[] sheets, int seed)
{
    foreach (var (letter, file) in BlindSheets.Make(sheets, output, seed).OrderBy(k => k.Key))
        Console.WriteLine(letter);
    Console.WriteLine($"{sheets.Length} sheets in {Path.GetFullPath(output)}, key in {BlindSheets.KeyFile}");
    return 0;
}

static async Task<int> Scenes(IConfiguration config, string[] args, string scriptRun)
{
    var root = WorkspaceRoot();
    var (_, stageModels, llm) = await Connect(config);
    var runs = new RunStore(Path.Combine(root, "runs"));
    var runner = new StageRunner(llm, runs);
    var prompts = new PromptRegistry(Path.Combine(root, "prompts"));
    var platform = Option(args, "--platform") ?? "vk";
    var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([platform], ["1x1"], [30]), PlatformProfiles.Default).Targets.Single();
    var concept = runs.LoadInput<Concept>(scriptRun, "concept");
    var script = runs.LoadOutput<VideoScript>(scriptRun);
    var facts = runs.LoadInput<SiteFacts>(scriptRun, "facts");
    var cost = 0m;

    string planRun;
    SceneProject planned;
    if (Option(args, "--plan") is { } saved)
    {
        planRun = saved;
        planned = SceneProject.Load(Path.Combine(runs.Root, saved, SceneDirectionStage.Project, SceneProject.FileName));
    }
    else
    {
        var like = Option(args, "--like");
        var seed = like is not null ? runs.LoadInput<int>(like, "seed") : int.Parse(Option(args, "--seed") ?? Random.Shared.Next().ToString());
        var axes = like is not null ? runs.LoadInput<Dictionary<string, string>>(like, "axes") : Directing.Choose(Creoteca.Render.Dictionaries.Vocabularies.Default, seed, Directing.Recent(runs), Known(runs.LoadInput<Brief>(scriptRun, "brief"), facts));
        Console.WriteLine($"seed {seed}: {string.Join(", ", axes.Select(a => $"{a.Key} {a.Value}"))}");
        var direction = await new SceneDirectionStage(runner, prompts).RunAsync(
            facts, runs.LoadInput<Brief>(scriptRun, "brief"), script, SceneDirectionStage.ShortSteps(concept, script), target, scriptRun,
            Option(args, "--model") ?? stageModels[SceneDirectionStage.ModelKey], Option(args, "--wishes"), concept.Hero, concept.Format, stageModels.GetValueOrDefault(ClaimCheck.StageName), reasoningEffort: Option(args, "--reasoning") is "default" ? null : Option(args, "--reasoning") ?? "low", axes: axes, seed: seed);
        cost += direction.Cost;
        Console.WriteLine($"{SceneDirectionStage.StageName} {direction.RunId}: {(direction.Success ? "ok" : "failed")}, cost {direction.Cost}");
        foreach (var line in direction.Success ? direction.Warnings ?? [] : direction.Errors)
            Console.WriteLine($"  {line}");
        if (!direction.Success)
            return 2;
        planRun = direction.RunId;
        planned = direction.Value!;
    }
    var project = Path.Combine(runs.Root, planRun, SceneDirectionStage.Project);
    Console.WriteLine(SceneDirectionStage.ShotList(planned.Plan, script));
    target = target with { Duration = SceneChecks.Durations(planned.Plan).Max() };

    var graphics = await new GraphicsStage(runner, prompts).RunAsync(planned.Plan, target, project, planned.Assets, stageModels[GraphicsStage.StageName], planRun);
    cost += graphics.Cost;
    Console.WriteLine($"{GraphicsStage.StageName} {graphics.RunId}: {(graphics.Success ? "ok" : "failed")}, cost {graphics.Cost}");
    foreach (var line in graphics.Success ? graphics.Warnings ?? [] : graphics.Errors)
        Console.WriteLine($"  {line}");
    if (!graphics.Success)
        return 2;
    var scenes = planned with { Plan = graphics.Value! };
    scenes.Save(project);
    File.Copy(Path.Combine(runs.Root, graphics.RunId, GraphicsStage.StatesSheet), Path.Combine(project, GraphicsStage.StatesSheet), true);

    foreach (var format in DirectionStage.Formats(target))
    {
        var sheet = await SceneCompiler.SheetAsync(scenes.Plan, format, project, scenes.Assets);
        var sheetFile = Path.Combine(project, $"sheet-{format.Format}.png");
        File.WriteAllBytes(sheetFile, sheet);
        Console.WriteLine($"sheet {sheetFile}");
        if (!args.Contains("--review"))
            continue;
        var review = await new PlanReviewStage(runner, prompts).RunAsync(sheet, SceneDirectionStage.ShotList(scenes.Plan, script) + Decisions(runs, planRun), format, planRun, stageModels[ArtReviewStage.StageName],
            prompt: prompts.Latest("plan-review", "scenes"), times: SceneCompiler.Times(scenes.Plan, format));
        cost += review.Cost;
        if (review.Value is { } verdict)
        {
            Console.WriteLine($"[{format.Format}] review {verdict.Score}/5: {verdict.Comment}");
            foreach (var fix in verdict.Fixes)
                Console.WriteLine($"  {fix.Target}: {fix.Problem} → {fix.Fix}");
        }
    }

    var scenesPath = Path.Combine(project, SceneProject.FileName);
    var durations = (Option(args, "--duration") ?? ((int)SceneChecks.ShortSeconds).ToString()).Split(',').Select(int.Parse).ToList();
    if (args.Contains("--render") && scenes.Plan.Only15 == true && durations.Contains((int)SceneChecks.LongSeconds))
        Console.WriteLine($"{SceneChecks.LongSeconds} с: не собран, на сайте нет доводов сверх {SceneChecks.ShortSeconds} с");
    if (args.Contains("--render"))
        foreach (var format in DirectionStage.Formats(target))
            foreach (var duration in SceneChecks.Durations(scenes.Plan).Where(durations.Contains))
                if (await RenderScenes(scenesPath, Path.Combine(project, "out"), platform, format.Format, duration) != 0)
                    return 3;
    Console.WriteLine($"saved {scenesPath}, cost {cost}");
    return 0;
}

static async Task<int> Graphics(IConfiguration config, string projectArg, string? model, string reasoning, string platform)
{
    var root = WorkspaceRoot();
    var path = Path.GetFullPath(projectArg);
    var project = Path.GetDirectoryName(path)!;
    var scenes = SceneProject.Load(path);
    var (_, stageModels, llm) = await Connect(config);
    var runs = new RunStore(Path.Combine(root, "runs"));
    var stage = new GraphicsStage(new StageRunner(llm, runs), new PromptRegistry(Path.Combine(root, "prompts")));
    var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([platform], ["1x1"], [30]), PlatformProfiles.Default).Targets.Single();
    var result = await stage.RunAsync(scenes.Plan, target, project, scenes.Assets, model ?? stageModels[GraphicsStage.StageName], reasoningEffort: reasoning == "default" ? null : reasoning);
    Console.WriteLine($"{GraphicsStage.StageName} {result.RunId}: {(result.Success ? "ok" : "failed")}, cost {result.Cost}");
    foreach (var line in result.Success ? result.Warnings ?? [] : result.Errors)
        Console.WriteLine($"  {line}");
    if (!result.Success)
        return 2;
    (scenes with { Plan = result.Value! }).Save(project);
    var sheet = Path.Combine(runs.Root, result.RunId, GraphicsStage.StatesSheet);
    if (File.Exists(sheet))
        File.Copy(sheet, Path.Combine(project, GraphicsStage.StatesSheet), true);
    Console.WriteLine($"saved {path}");
    return 0;
}

static async Task<int> RenderScenes(string projectArg, string outputArg, string platform, string format, int duration)
{
    var path = Path.GetFullPath(projectArg);
    var project = Path.GetDirectoryName(path)!;
    var scenes = SceneProject.Load(path);
    if (!SceneChecks.Durations(scenes.Plan).Contains(duration))
    {
        Console.Error.WriteLine($"{duration} с: не собран, ролик только на {SceneChecks.Durations(scenes.Plan).Max()} с — на сайте нет доводов для более длинной версии");
        return 5;
    }
    var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([platform], [format], [duration]), PlatformProfiles.Default).Targets.Single();
    var compiled = await SceneCompiler.CompileAsync(scenes.Plan, target, project, scenes.Assets);
    foreach (var error in compiled.Errors.Concat(compiled.Collisions))
        Console.WriteLine($"warning: {error}");
    foreach (var note in compiled.Notes)
        Console.WriteLine($"note: {note}");
    var compositionPath = Path.Combine(project, $"composition-{format}-{duration}s.json");
    File.WriteAllText(compositionPath, compiled.Composition.ToJson());
    return await RenderComposition(compositionPath, outputArg, platform, format);
}

static async Task<int> RenderComposition(string compositionArg, string outputArg, string platform, string? format)
{
    var compositionPath = Path.GetFullPath(compositionArg);
    var json = File.ReadAllText(compositionPath);
    var composition = Composition.Parse(json);
    var profiles = PlatformProfiles.Default;
    var target = RenderTargets.Resolve(new Creoteca.Render.Model.Targets([platform], [format ?? composition.Format], [composition.Duration]), profiles).Targets.Single();
    var project = Path.GetDirectoryName(compositionPath)!;
    if (target.Format != composition.Format || AdaptiveComposition.Exists(project))
    {
        if (!AdaptiveComposition.Exists(project))
        {
            Console.Error.WriteLine($"{compositionPath} is built for {composition.Format} only; another format needs an adaptive plan");
            return 2;
        }
        (composition, var layoutErrors) = await AdaptiveComposition.ForFormatAsync(project, target);
        foreach (var error in layoutErrors)
            Console.WriteLine($"warning: {error}");
        json = composition.ToJson();
        File.WriteAllText(Path.Combine(project, $"composition-{target.Format}.json"), json);
    }
    var output = Path.Combine(Path.GetFullPath(outputArg), target.FileName);
    try
    {
        var started = DateTime.UtcNow;
        await SceneRenderer.RenderCompositionAsync(json, Path.GetDirectoryName(compositionPath)!, target, output);
        var info = await MediaProbe.ProbeAsync(output);
        var problems = MediaCheck.Check(info, target, profiles.Get(target.Platform));
        Console.WriteLine($"{output}: {info.VideoCodec} {info.PixelFormat} {info.Width}x{info.Height} {info.Fps} fps {info.Duration:0.00} s, audio {info.AudioCodec}, {info.SizeBytes / 1024} KB, rendered in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
        foreach (var problem in problems)
            Console.WriteLine($"  profile check failed: {problem}");
        return problems.Count > 0 ? 3 : 0;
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
        Console.WriteLine($"{model.Id,-32} {model.Tier,-6} in {catalog.Currency}{info.PromptPrice * 1_000_000:0.###}/M  out {catalog.Currency}{info.CompletionPrice * 1_000_000:0.###}/M  {stages}");
    }

    var apiKey = config[options.ApiKeyVariable] ?? config["OpenRouter:ApiKey"];
    if (string.IsNullOrEmpty(apiKey))
    {
        Console.WriteLine($"{options.ApiKeyVariable} is not set, skipping the test call");
        return 0;
    }

    var probeModel = stageModels["Ingest"];
    var llm = new LlmClient(OpenRouterChat.Create(options, apiKey), catalog);
    var reply = await llm.CompleteAsync([new ChatMessage(ChatRole.User, "Ответь одним словом: готово")], probeModel, null, 0);
    Console.WriteLine($"test call {probeModel}: \"{reply.Text.Trim()}\", {reply.InputTokens}+{reply.OutputTokens} tokens, {catalog.Currency}{reply.Cost:0.########} ({reply.CostSource}), {reply.Latency.TotalMilliseconds:0} ms");
    return 0;
}
