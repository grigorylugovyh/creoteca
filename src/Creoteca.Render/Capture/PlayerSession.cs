using System.Text.Json;
using Microsoft.Playwright;

namespace Creoteca.Render.Capture;

public sealed class PlayerSession : IAsyncDisposable
{
    const string Origin = "https://creoteca.local";

    static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".webm"] = "video/webm",
        [".woff2"] = "font/woff2",
    };

    readonly IPlaywright playwright;
    readonly IBrowser browser;
    readonly IPage page;

    PlayerSession(IPlaywright playwright, IBrowser browser, IPage page, RenderTarget target)
    {
        this.playwright = playwright;
        this.browser = browser;
        this.page = page;
        Target = target;
    }

    public RenderTarget Target { get; }

    public static async Task<PlayerSession> OpenAsync(string documentJson, string assetRoot, RenderTarget target)
    {
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            Args = ["--force-color-profile=srgb", "--font-render-hinting=none", "--disable-lcd-text"],
        });
        var page = await browser.NewPageAsync(new()
        {
            ViewportSize = new() { Width = target.Width, Height = target.Height },
            DeviceScaleFactor = 1,
        });
        var session = new PlayerSession(playwright, browser, page, target);

        var fontsRoot = Path.Combine(AppContext.BaseDirectory, "fonts");
        await page.RouteAsync("**/*", route => Serve(route, Path.GetFullPath(assetRoot), fontsRoot));
        await page.GotoAsync($"{Origin}/player.html");
        var targetJson = JsonSerializer.Serialize(new { target.Format, target.Width, target.Height, target.Fps, target.Duration, Safe = target.SafeInsets }, JsonSerializerOptions.Web);
        await page.EvaluateAsync("([d, t]) => window.__creoteca.load(JSON.parse(d), JSON.parse(t))", new[] { documentJson, targetJson });
        return session;
    }

    public Task SeekAsync(double seconds) => page.EvaluateAsync("s => window.__creoteca.seek(s)", seconds);

    public async Task<byte[]> CaptureAsync(double seconds)
    {
        await SeekAsync(seconds);
        return await page.ScreenshotAsync(new() { Type = ScreenshotType.Png });
    }

    public Task<T> EvaluateAsync<T>(string expression, object? arg = null) => page.EvaluateAsync<T>(expression, arg);

    public async Task RenderFramesAsync(int startFrame, int endFrame, Func<byte[], Task> sink)
    {
        for (var i = startFrame; i < endFrame; i++)
            await sink(await CaptureAsync((double)i / Target.Fps));
    }

    public async ValueTask DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    static Task Serve(IRoute route, string assetRoot, string fontsRoot)
    {
        var uri = new Uri(route.Request.Url);
        if (!route.Request.Url.StartsWith(Origin + "/"))
            return route.AbortAsync();

        var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
        if (path.StartsWith("doc/"))
            return ServeFile(route, assetRoot, path["doc/".Length..]);
        if (path.StartsWith("fonts/"))
            return ServeFile(route, fontsRoot, path["fonts/".Length..]);

        var stream = typeof(PlayerSession).Assembly.GetManifestResourceStream($"Creoteca.Render.Player.{path}");
        if (stream is null)
            return route.FulfillAsync(new() { Status = 404 });
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        stream.Dispose();
        return route.FulfillAsync(new() { Status = 200, ContentType = ContentTypeOf(path), BodyBytes = memory.ToArray() });
    }

    static Task ServeFile(IRoute route, string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar) || !File.Exists(full))
            return route.FulfillAsync(new() { Status = 404 });
        return route.FulfillAsync(new() { Status = 200, ContentType = ContentTypeOf(full), BodyBytes = File.ReadAllBytes(full) });
    }

    static string ContentTypeOf(string path) =>
        ContentTypes.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");
}
