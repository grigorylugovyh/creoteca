using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Playwright;

namespace Creoteca.Poc.Web.Tests;

static class Repo
{
    public static string Root { get; } = FindRoot();

    public static string Path(string relative) => System.IO.Path.Combine(Root, relative);

    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Creoteca.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Creoteca.slnx not found");
    }
}

public sealed class WebApp : IAsyncLifetime
{
    Process? process;
    IPlaywright? playwright;

    public string BaseUrl { get; private set; } = "";

    public string RunsRoot { get; } = Path.Combine(Path.GetTempPath(), $"creoteca-web-runs-{Guid.NewGuid():N}");

    public string PromptsRoot { get; } = Path.Combine(Path.GetTempPath(), $"creoteca-web-prompts-{Guid.NewGuid():N}");

    public IBrowser Browser { get; private set; } = null!;

    public HttpClient Http { get; } = new();

    public async ValueTask InitializeAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        BaseUrl = $"http://127.0.0.1:{port}";

        var dll = Repo.Path("src/Creoteca.Poc.Web/bin/Debug/net10.0/Creoteca.Poc.Web.dll");
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(dll)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { dll, "--urls", BaseUrl })
            start.ArgumentList.Add(arg);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        start.Environment["Creoteca__Root"] = Repo.Root;
        start.Environment["Creoteca__RunsRoot"] = RunsRoot;
        start.Environment["Creoteca__PromptsRoot"] = PromptsRoot;
        foreach (var file in Directory.GetFiles(Repo.Path("prompts"), "*.md", SearchOption.AllDirectories))
        {
            var target = Path.Combine(PromptsRoot, Path.GetRelativePath(Repo.Path("prompts"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
        start.Environment["Creoteca__FakeLlm"] = "true";
        start.Environment["OpenRouter__CatalogFile"] = Repo.Path("fixtures/openrouter/models.json");
        start.Environment["OpenRouter__Models__100__Id"] = "anthropic/claude-haiku-5.5";
        start.Environment["OpenRouter__Models__100__Tier"] = "cheap";
        start.Environment["OpenRouter__Models__101__Id"] = "deepseek/deepseek-v4.1-flash";
        start.Environment["OpenRouter__Models__101__Tier"] = "cheap";
        process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            try
            {
                if ((await Http.GetAsync(BaseUrl)).IsSuccessStatusCode)
                    break;
            }
            catch (HttpRequestException)
            {
            }
            if (process.HasExited || DateTime.UtcNow > deadline)
                throw new InvalidOperationException($"Web app did not start at {BaseUrl}");
            await Task.Delay(250);
        }

        playwright = await Playwright.CreateAsync();
        Browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
    }

    public async Task<IPage> OpenAsync(string path)
    {
        var page = await Browser.NewPageAsync(new() { ViewportSize = new() { Width = 1600, Height = 1000 } });
        await page.GotoAsync(BaseUrl + path);
        await page.WaitForSelectorAsync("[data-interactive='True']");
        return page;
    }

    public async ValueTask DisposeAsync()
    {
        await Browser.DisposeAsync();
        playwright?.Dispose();
        if (process is { HasExited: false })
            process.Kill(true);
        process?.Dispose();
        Http.Dispose();
    }
}

[CollectionDefinition("web")]
public sealed class WebCollection : ICollectionFixture<WebApp>;
