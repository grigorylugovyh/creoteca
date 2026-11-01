using Creoteca.Generation.Jobs;
using Creoteca.Generation.Runs;
using Creoteca.Poc.Web;
using Creoteca.Poc.Web.Components;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "creoteca.json"))
    .AddUserSecrets(typeof(Program).Assembly, optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

builder.Services.AddSingleton<Workspace>();
builder.Services.AddSingleton(sp => new RunStore(sp.GetRequiredService<Workspace>().RunsRoot));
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
app.MapGet("/preview/{scope}/{**path}", (string scope, string path, Workspace workspace) => Workspace.Preview(scope, path, workspace));
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
