using Creoteca.Generation.Jobs;
using Creoteca.Generation.Labs;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Poc.Web;
using Creoteca.Poc.Web.Components;
using Creoteca.Render.Capture;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "creoteca.json"))
    .AddUserSecrets(typeof(Program).Assembly, optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

var config = builder.Configuration;
var openRouter = config.GetSection("OpenRouter").Get<OpenRouterOptions>()!;
var stageModels = config.GetSection("StageModels").Get<Dictionary<string, string>>()!;
var catalog = config["OpenRouter:CatalogFile"] is { } catalogFile
    ? ModelCatalog.Parse(File.ReadAllText(catalogFile))
    : await ModelCatalog.LoadAsync(new HttpClient(), openRouter.BaseUrl);
ModelRegistry.Verify(openRouter, stageModels, catalog);

builder.Services.AddSingleton(openRouter);
builder.Services.AddSingleton(new StageModels(stageModels));
builder.Services.AddSingleton(catalog);
builder.Services.AddSingleton<Workspace>();
builder.Services.AddSingleton<IChatClient>(sp =>
    config.GetValue<bool>("Creoteca:FakeLlm")
        ? new FakeLlm(Path.Combine(sp.GetRequiredService<Workspace>().Root, "fixtures", "fake-llm"))
        : (config[openRouter.ApiKeyVariable] ?? config["OpenRouter:ApiKey"]) is { Length: > 0 } key
            ? OpenRouterChat.Create(openRouter, key)
            : new MissingKeyChatClient());
builder.Services.AddSingleton(sp => new LlmClient(sp.GetRequiredService<IChatClient>(), catalog));
builder.Services.AddSingleton(sp => new RunStore(sp.GetRequiredService<Workspace>().RunsRoot));
builder.Services.AddSingleton(sp => new StageRunner(sp.GetRequiredService<LlmClient>(), sp.GetRequiredService<RunStore>()));
builder.Services.AddSingleton(sp => new PromptRegistry(sp.GetRequiredService<Workspace>().PromptsRoot));
builder.Services.AddSingleton(sp => new PromptLab(sp.GetRequiredService<StageRunner>(), sp.GetRequiredService<PromptRegistry>(), Path.Combine(sp.GetRequiredService<Workspace>().RunsRoot, "labs"), stageModels.GetValueOrDefault(ClaimCheck.StageName)));
builder.Services.AddSingleton(sp => new JobStore(Path.Combine(sp.GetRequiredService<Workspace>().RunsRoot, "jobs")));
builder.Services.AddSingleton(sp => new JobQueue(sp.GetRequiredService<JobStore>(), 2));
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapGet("/preview/{scope}/{**path}", (string scope, string path, Workspace workspace, HttpResponse response) =>
{
    response.Headers.AccessControlAllowOrigin = "*";
    return Workspace.Preview(scope, path, workspace);
});
app.MapGet("/run-files/{runId}/{file}", (string runId, string file, Workspace workspace) =>
    file is "illustration.svg" or "output.json" && PlayerFiles.Resolve(workspace.RunsRoot, $"{runId}/{file}") is { } path && !runId.Contains("..")
        ? Results.File(path, PlayerFiles.ContentTypeOf(path))
        : Results.NotFound());
app.MapGet("/renders/{runId}/{file}", (string runId, string file, Workspace workspace) =>
    System.Text.RegularExpressions.Regex.IsMatch(file, @"^[a-z0-9\-]+\.mp4$") && workspace.ProjectRoot(runId) is { } project && PlayerFiles.Resolve(project, $"render/{file}") is { } path
        ? Results.File(path, "video/mp4", file, enableRangeProcessing: true)
        : Results.NotFound());
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public sealed record StageModels(IReadOnlyDictionary<string, string> ByStage);
