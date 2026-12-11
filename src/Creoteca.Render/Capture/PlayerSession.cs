using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Render.Model;
using Microsoft.Playwright;

namespace Creoteca.Render.Capture;

public sealed partial class PlayerSession : IAsyncDisposable
{
    const string Origin = "https://creoteca.local";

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

    public ConcurrentQueue<string> BlockedRequests { get; } = new();

    public static async Task<PlayerSession> OpenAsync(string documentJson, string assetRoot, RenderTarget target)
    {
        var session = await LaunchAsync(assetRoot, target, "player.html");
        await session.page.EvaluateAsync("([d, t]) => window.__creoteca.load(JSON.parse(d), JSON.parse(t))", new[] { documentJson, target.PlayerJson() });
        return session;
    }

    public static async Task<PlayerSession> OpenCompositionAsync(Composition composition, string assetRoot, RenderTarget target)
    {
        var session = await LaunchAsync(assetRoot, target, "composition.html");
        await session.page.EvaluateAsync("([c, t]) => window.__creoteca.load(JSON.parse(c), JSON.parse(t))", new[] { composition.ToJson(), target.PlayerJson() });
        return session;
    }

    static async Task<PlayerSession> LaunchAsync(string assetRoot, RenderTarget target, string pageName)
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

        await page.RouteAsync("**/*", route => Serve(route, assetRoot, session.BlockedRequests));
        await page.GotoAsync($"{Origin}/{pageName}");
        return session;
    }

    public Task SeekAsync(double seconds) => page.EvaluateAsync("s => window.__creoteca.seek(s)", seconds);

    public async Task<byte[]> CaptureAsync(double seconds)
    {
        await SeekAsync(seconds);
        return await page.ScreenshotAsync(new() { Type = ScreenshotType.Png });
    }

    public Task<T> EvaluateAsync<T>(string expression, object? arg = null) => page.EvaluateAsync<T>(expression, arg);

    public async Task<IReadOnlyList<FrameText>> InspectAsync(double seconds, bool touches = false)
    {
        var texts = await page.EvaluateAsync<JsonElement>("([s, d]) => window.__creoteca.inspect(s, d)", new object[] { seconds, touches });
        return texts.Deserialize<List<FrameText>>(JsonSerializerOptions.Web)!;
    }

    public async Task<byte[]> CaptureWithoutTextAsync(double seconds)
    {
        await page.EvaluateAsync("() => window.__creoteca.hideText(true)");
        var png = await CaptureAsync(seconds);
        await page.EvaluateAsync("() => window.__creoteca.hideText(false)");
        return png;
    }

    public async Task<double?[]> BackgroundLuminanceAsync(byte[] png, IReadOnlyList<TextPart> parts)
    {
        var boxes = parts.Select(t => new[] { t.X, t.Y, t.Width, t.Height }).ToArray();
        var luminance = await page.EvaluateAsync<System.Text.Json.JsonElement>("([png, boxes]) => window.__creoteca.measure(png, boxes)", new object[] { Convert.ToBase64String(png), boxes });
        return luminance.Deserialize<double?[]>()!;
    }

    public Task<double> DifferentPixelsAsync(byte[] first, byte[] second, int tolerance) =>
        first.AsSpan().SequenceEqual(second)
            ? Task.FromResult(0d)
            : page.EvaluateAsync<double>("([a, b, t]) => window.__creoteca.differs(a, b, t)", new object[] { Convert.ToBase64String(first), Convert.ToBase64String(second), tolerance });

    public async Task<byte[]> ContactSheetAsync(IReadOnlyList<double> times, int columns, int cellWidth, Rect? crop = null)
    {
        var frames = new List<string>();
        foreach (var time in times)
        {
            await SeekAsync(time);
            var png = await page.ScreenshotAsync(new()
            {
                Type = ScreenshotType.Png,
                Clip = crop is null ? null : new() { X = (float)crop.X, Y = (float)crop.Y, Width = (float)crop.Width, Height = (float)crop.Height },
            });
            frames.Add(Convert.ToBase64String(png));
        }
        var labels = times.Select(t => $"{t.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} s").ToArray();
        var sheet = await page.EvaluateAsync<string>("([frames, labels, columns, width]) => window.__creoteca.sheet(frames, labels, columns, width)", new object[] { frames, labels, columns, cellWidth });
        return Convert.FromBase64String(sheet);
    }

    public async Task<MotionReport> MotionAsync(double step = 0.25)
    {
        var motion = await page.EvaluateAsync<JsonElement>("s => window.__creoteca.motion(s)", step);
        return motion.Deserialize<MotionReport>(JsonSerializerOptions.Web)!;
    }

    public async Task<IReadOnlyList<ElementBox>> BoxesAsync(double seconds)
    {
        var boxes = await page.EvaluateAsync<JsonElement>("s => window.__creoteca.boxes(s)", seconds);
        return boxes.Deserialize<List<ElementBox>>(JsonSerializerOptions.Web)!;
    }

    public async Task<IReadOnlyList<Creoteca.Render.Layout.LayoutBox>> LayoutAsync(string html, string css)
    {
        var boxes = await page.EvaluateAsync<JsonElement>("([h, c]) => window.__creoteca.layout(h, c)", new object[] { html, css });
        return boxes.Deserialize<List<Creoteca.Render.Layout.LayoutBox>>(JsonSerializerOptions.Web)!;
    }

    public async Task<Rect?> RectAsync(string id, double seconds)
    {
        var rect = await page.EvaluateAsync<JsonElement>("([id, s]) => window.__creoteca.rect(id, s)", new object[] { id, seconds });
        return rect.ValueKind == JsonValueKind.Null ? null : rect.Deserialize<Rect>(JsonSerializerOptions.Web);
    }

    public async Task<Placement?> PlacementAsync(string id, double seconds)
    {
        var placement = await page.EvaluateAsync<JsonElement>("([id, s]) => window.__creoteca.placement(id, s)", new object[] { id, seconds });
        return placement.ValueKind == JsonValueKind.Null ? null : placement.Deserialize<Placement>(JsonSerializerOptions.Web);
    }

    public async Task<IReadOnlyList<ShapeChange>> ShapesAsync()
    {
        var shapes = await page.EvaluateAsync<JsonElement>("() => window.__creoteca.shapes()");
        return shapes.Deserialize<List<ShapeChange>>(JsonSerializerOptions.Web)!;
    }

    public async Task<IReadOnlyList<RuntimeError>> RuntimeErrorsAsync()
    {
        var errors = await page.EvaluateAsync<JsonElement>("() => window.__creoteca.errors()");
        return errors.Deserialize<List<RuntimeError>>(JsonSerializerOptions.Web)!;
    }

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

    static Task Serve(IRoute route, string assetRoot, ConcurrentQueue<string> blocked)
    {
        var uri = new Uri(route.Request.Url);
        if (!route.Request.Url.StartsWith(Origin + "/"))
        {
            if (!route.Request.Url.StartsWith("data:"))
                blocked.Enqueue(route.Request.Url);
            return route.AbortAsync();
        }

        var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
        if (path.StartsWith("doc/"))
            return ServeFile(route, PlayerFiles.Resolve(assetRoot, path["doc/".Length..]));
        if (path.StartsWith("assets/"))
            return ServeFile(route, PlayerFiles.Resolve(assetRoot, path));
        if (path.StartsWith("fonts/") || path.StartsWith("icons/"))
            return ServeFile(route, PlayerFiles.Resolve(PlayerFiles.LibraryRoot, path));

        var file = PlayerFiles.Read(path);
        return file is null
            ? route.FulfillAsync(new() { Status = 404 })
            : route.FulfillAsync(new() { Status = 200, ContentType = file.ContentType, BodyBytes = file.Bytes });
    }

    static Task ServeFile(IRoute route, string? full)
    {
        if (full is null)
            return route.FulfillAsync(new() { Status = 404 });

        var bytes = File.ReadAllBytes(full);
        if (route.Request.Headers.TryGetValue("range", out var range) && RangePattern().Match(range) is { Success: true } match)
        {
            var from = long.Parse(match.Groups[1].Value);
            var to = match.Groups[2].Value.Length > 0 ? Math.Min(long.Parse(match.Groups[2].Value), bytes.Length - 1) : bytes.Length - 1;
            return route.FulfillAsync(new()
            {
                Status = 206,
                ContentType = PlayerFiles.ContentTypeOf(full),
                BodyBytes = bytes[(int)from..(int)(to + 1)],
                Headers = new Dictionary<string, string> { ["Content-Range"] = $"bytes {from}-{to}/{bytes.Length}", ["Accept-Ranges"] = "bytes" },
            });
        }
        return route.FulfillAsync(new()
        {
            Status = 200,
            ContentType = PlayerFiles.ContentTypeOf(full),
            BodyBytes = bytes,
            Headers = new Dictionary<string, string> { ["Accept-Ranges"] = "bytes" },
        });
    }

    [GeneratedRegex(@"^bytes=(\d+)-(\d*)$")]
    private static partial Regex RangePattern();

}

public sealed record FrameText(string? Id, string? Role, string Text, double X, double Y, double Width, double Height, double FontSize, double Opacity, double? Luminance = null, string[]? Ancestors = null, string[]? Wrapped = null, string? Position = null, string? CoveredBy = null, bool Partial = false, IReadOnlyList<TextPart>? Parts = null, bool Clipped = false, string[]? Touches = null, IReadOnlyList<Rect>? Inks = null);

public sealed record TextPart(string Text, double X, double Y, double Width, double Height, double? Luminance, double FontSize = 0);

public sealed record RuntimeError(string Code, string Message);

public sealed record MotionTween(string Target, double Start, double Duration, string Ease, string[] Properties);

public sealed record MotionSample(double Time, int Elements);

public sealed record ElementBox(int Key, string Target, double X, double Y, double Width, double Height, double Opacity);


public sealed record Rect(double X, double Y, double Width, double Height);

public sealed record Placement(bool Placed, double X, double Y, double Width, double Height, double Visible = 1);


public sealed record ShapeChange(string Target, double Start, string Method, bool Compatible);

public sealed record MotionReport(IReadOnlyList<MotionTween> Tweens, IReadOnlyList<MotionSample> Density);
