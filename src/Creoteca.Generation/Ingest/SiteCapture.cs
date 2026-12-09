using System.Text.Json;
using Creoteca.Render.Encoding;
using Microsoft.Playwright;

namespace Creoteca.Generation.Ingest;

public sealed record CaptureOptions(
    int TimeoutMs = 30_000,
    long MaxPageBytes = 25 * 1024 * 1024,
    int MaxImages = 24,
    long MaxImageBytes = 10 * 1024 * 1024,
    int MaxVideos = 2,
    long MaxVideoBytes = 100 * 1024 * 1024,
    int MinImageSide = 150);

public sealed class UnusablePageException(string message) : Exception(message);

public static class SiteCapture
{
    const string ColorsScript = """
        () => {
          const hex = c => {
            const m = c && c.match(/rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?\)/);
            if (!m || (m[4] !== undefined && +m[4] < 0.5)) return null;
            return '#' + [m[1], m[2], m[3]].map(v => (+v).toString(16).padStart(2, '0')).join('').toUpperCase();
          };
          const background = el => {
            for (let e = el; e; e = e.parentElement) { const c = hex(getComputedStyle(e).backgroundColor); if (c) return c; }
            return '#FFFFFF';
          };
          const surfaces = new Map();
          for (let x = 0.05; x < 1; x += 0.1)
            for (let y = 0.05; y < 1; y += 0.1) {
              const el = document.elementFromPoint(innerWidth * x, innerHeight * y);
              if (!el || el.tagName === 'IMG' || el.tagName === 'VIDEO') continue;
              const c = background(el);
              surfaces.set(c, (surfaces.get(c) ?? 0) + 1);
            }
          const counts = new Map();
          const add = c => { if (c) counts.set(c, (counts.get(c) ?? 0) + 1); };
          for (const b of [...document.querySelectorAll('button, a[class*=btn], a[class*=button], [role=button], input[type=submit]')].slice(0, 60)) {
            add(hex(getComputedStyle(b).backgroundColor));
            add(hex(getComputedStyle(b).color));
          }
          for (const h of [...document.querySelectorAll('h1, h2')].slice(0, 10)) add(hex(getComputedStyle(h).color));
          const byCount = map => [...map.entries()].sort((a, b) => b[1] - a[1]).map(e => e[0]);
          const header = document.querySelector('header, .header, [class*=header]');
          return {
            background: byCount(surfaces)[0] ?? background(document.body),
            text: hex(getComputedStyle(document.querySelector('h1') ?? document.body).color),
            header: header ? background(header) : null,
            candidates: [...new Set([...byCount(surfaces), ...byCount(counts)])].slice(0, 10),
          };
        }
        """;

    const string ImagesScript = """
        () => {
          const out = [];
          for (const img of document.images) {
            if (!img.currentSrc || img.currentSrc.startsWith('data:')) continue;
            const r = img.getBoundingClientRect();
            out.push({ url: img.currentSrc, area: Math.round(r.width * r.height), alt: img.alt || null });
          }
          for (const el of document.querySelectorAll('body *')) {
            const bg = getComputedStyle(el).backgroundImage;
            if (!bg || bg === 'none') continue;
            const r = el.getBoundingClientRect();
            if (r.width < 300 || r.height < 200) continue;
            for (const m of bg.matchAll(/url\(["']?([^"')]+)["']?\)/g))
              if (!m[1].startsWith('data:')) out.push({ url: new URL(m[1], location.href).href, area: Math.round(r.width * r.height), alt: null });
          }
          return out;
        }
        """;

    const string ScrollScript = """
        async () => {
          for (let i = 0; i < 25 && window.scrollY + innerHeight < document.body.scrollHeight; i++) {
            window.scrollBy(0, innerHeight);
            await new Promise(r => setTimeout(r, 250));
          }
          window.scrollTo(0, 0);
        }
        """;

    public static async Task<SiteSnapshot> CaptureAsync(Uri url, string sitesRoot, UrlGuard guard, CaptureOptions? options = null)
    {
        options ??= new CaptureOptions();
        await guard.CheckAsync(url);

        var fetchedAt = DateTimeOffset.UtcNow;
        var host = url.Host.StartsWith("www.") ? url.Host[4..] : url.Host;
        var directory = Path.GetFullPath(Path.Combine(sitesRoot, $"{host}-{fetchedAt:yyyy-MM-dd}"));
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
        Directory.CreateDirectory(directory);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 },
            Locale = "ru-RU",
            ServiceWorkers = ServiceWorkerPolicy.Block,
        });

        var allowedHosts = new Dictionary<string, bool>();
        long pageBytes = 0;
        await context.RouteAsync("**/*", async route =>
        {
            var requestUrl = new Uri(route.Request.Url);
            if (requestUrl.Scheme is "data" or "blob")
            {
                await route.ContinueAsync();
                return;
            }
            if (!await IsAllowedAsync(requestUrl, guard, allowedHosts) || Interlocked.Read(ref pageBytes) > options.MaxPageBytes)
            {
                await route.AbortAsync("blockedbyclient");
                return;
            }
            try
            {
                var response = await route.FetchAsync(new() { MaxRedirects = 0, Timeout = options.TimeoutMs });
                var body = await response.BodyAsync();
                Interlocked.Add(ref pageBytes, body.Length);
                await route.FulfillAsync(new() { Response = response, BodyBytes = body });
            }
            catch (PlaywrightException)
            {
                await route.AbortAsync("failed");
            }
        });

        var page = await context.NewPageAsync();
        var answer = await page.GotoAsync(url.ToString(), new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = options.TimeoutMs });
        try
        {
            await page.WaitForLoadStateAsync(LoadState.Load, new() { Timeout = options.TimeoutMs });
        }
        catch (TimeoutException)
        {
        }
        await page.EvaluateAsync(ScrollScript);
        await page.WaitForTimeoutAsync(1000);
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory, "screenshot.png") });

        var html = await page.ContentAsync();
        await File.WriteAllTextAsync(Path.Combine(directory, "page.html"), html);
        var finalUrl = new Uri(page.Url);
        var colors = await page.EvaluateAsync<JsonElement>(ColorsScript);
        var rendered = (await page.EvaluateAsync<JsonElement>(ImagesScript)).EnumerateArray()
            .Select(i => (Url: i.GetProperty("url").GetString()!, Area: i.GetProperty("area").GetInt64(), Alt: Str(i, "alt")))
            .GroupBy(i => i.Url)
            .Select(g => g.MaxBy(i => i.Area))
            .ToList();
        var facts = PageExtractor.Extract(html, finalUrl);
        if (Unusable(answer?.Status, facts) is { } reason)
        {
            Directory.Delete(directory, true);
            throw new UnusablePageException($"{url}: {reason}");
        }

        var warnings = new List<string>();
        using var http = new GuardedHttp(guard);
        var assets = new List<SiteAsset>();
        await DownloadImagesAsync(facts, rendered, directory, http, options, assets, warnings);
        await DownloadVideosAsync(facts, directory, http, options, assets, warnings);

        var snapshot = new SiteSnapshot(
            url.ToString(),
            finalUrl.ToString(),
            fetchedAt,
            facts,
            new PageColors(
                Str(colors, "background"),
                Str(colors, "text"),
                Str(colors, "header"),
                colors.GetProperty("candidates").EnumerateArray().Select(c => c.GetString()!).ToList()),
            assets)
        {
            Directory = directory,
            Warnings = warnings,
        };
        snapshot.Save();
        return snapshot;
    }

    public const int MinWords = 50;

    public static string? Unusable(int? status, PageFacts page)
    {
        if (status >= 400)
            return $"the site answered {status}: the page is missing or closed to the robot, there is nothing to build a video from";
        var words = page.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (words < MinWords && page.Images.Count == 0)
            return $"the page has almost no text ({words} words) and no images: it is empty or a bot check, there is nothing to build a video from";
        return null;
    }

    static async Task<bool> IsAllowedAsync(Uri url, UrlGuard guard, Dictionary<string, bool> cache)
    {
        var key = $"{url.Scheme}://{url.Host}";
        lock (cache)
            if (cache.TryGetValue(key, out var known))
                return known;
        bool allowed;
        try
        {
            await guard.CheckAsync(url);
            allowed = true;
        }
        catch (BlockedUrlException)
        {
            allowed = false;
        }
        lock (cache)
            cache[key] = allowed;
        return allowed;
    }

    public static string? Rejection(string role, int? width, int? height, long renderedArea, CaptureOptions options)
    {
        if (role != "content")
            return null;
        if (width is { } w && height is { } h)
            return Math.Min(w, h) < options.MinImageSide ? $"too small: {w}×{h}, the short side must be at least {options.MinImageSide} px to fit a card or a thumbnail" : null;
        return renderedArea < (long)options.MinImageSide * options.MinImageSide ? $"too small on the page: {renderedArea} px², size unknown" : null;
    }

    static async Task DownloadImagesAsync(PageFacts facts, List<(string Url, long Area, string? Alt)> rendered, string directory, GuardedHttp http, CaptureOptions options, List<SiteAsset> assets, List<string> warnings)
    {
        var minArea = (long)options.MinImageSide * options.MinImageSide;
        var areas = rendered.ToDictionary(r => r.Url, r => r.Area);
        var candidates = facts.Images.Where(i => i.Role == "logo").ToList();
        if (candidates.Count == 0)
            candidates.AddRange(facts.Icons.Take(1).Select(icon => new ImageCandidate(icon, null, null, "logo")));
        candidates.AddRange(facts.Images.Where(i => i.Role == "product"));
        candidates.AddRange(rendered.Where(r => r.Area >= minArea).OrderByDescending(r => r.Area).Select(r => new ImageCandidate(r.Url, null, r.Alt, "content")));
        candidates.AddRange(facts.Images.Where(i => i.Role == "content"));
        candidates = candidates.DistinctBy(c => c.Url).ToList();

        Directory.CreateDirectory(Path.Combine(directory, "images"));
        foreach (var candidate in candidates)
        {
            if (assets.Count >= options.MaxImages)
                break;
            if (candidate.Role == "content" && candidate.Url.Split('?')[0].EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && areas.GetValueOrDefault(candidate.Url) < minArea)
                continue;
            if (AssetScreen.IsPlaceholder(candidate.Url))
            {
                warnings.Add($"skipped {candidate.Url}: placeholder");
                continue;
            }
            try
            {
                var bytes = await http.DownloadAsync(new Uri(candidate.Url), options.MaxImageBytes);
                var extension = ImageExtension(bytes);
                if (extension is null)
                {
                    warnings.Add($"skipped {candidate.Url}: unsupported image format");
                    continue;
                }
                var id = $"image-{assets.Count + 1}";
                var file = $"images/{assets.Count + 1}{extension}";
                var path = Path.Combine(directory, file);
                await File.WriteAllBytesAsync(path, bytes);

                var size = extension == ".svg" ? SvgSize(System.Text.Encoding.UTF8.GetString(bytes)) : await MediaProbe.ImageSizeAsync(path);
                if (Rejection(candidate.Role, size?.Width, size?.Height, areas.GetValueOrDefault(candidate.Url), options) is { } reason)
                {
                    File.Delete(path);
                    warnings.Add($"skipped {candidate.Url}: {reason}");
                    continue;
                }
                assets.Add(new SiteAsset(id, extension == ".svg" ? "svg" : "image", candidate.Role, file, candidate.Alt, size?.Width, size?.Height, null));
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or BlockedUrlException or TaskCanceledException)
            {
                warnings.Add($"skipped {candidate.Url}: {e.Message}");
            }
        }
    }

    static async Task DownloadVideosAsync(PageFacts facts, string directory, GuardedHttp http, CaptureOptions options, List<SiteAsset> assets, List<string> warnings)
    {
        var productVideos = facts.Product?.Videos ?? [];
        var index = 0;
        foreach (var url in facts.Videos.Take(options.MaxVideos))
        {
            index++;
            var source = Path.Combine(directory, "videos", $"{index}.source");
            var file = $"videos/{index}.webm";
            try
            {
                Directory.CreateDirectory(Path.Combine(directory, "videos"));
                await File.WriteAllBytesAsync(source, await http.DownloadAsync(new Uri(url), options.MaxVideoBytes));
                var output = Path.Combine(directory, file);
                await VideoTranscoder.TranscodeAsync(source, output);
                var info = await MediaProbe.ProbeAsync(output);
                assets.Add(new SiteAsset($"video-{index}", "video", productVideos.Contains(url) ? "product" : "content", file, null, info.Width, info.Height, info.Duration));
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or BlockedUrlException or TaskCanceledException)
            {
                warnings.Add($"skipped video {url}: {e.Message}");
            }
            finally
            {
                File.Delete(source);
            }
        }
    }

    public static (int Width, int Height)? SvgSize(string svg)
    {
        if (System.Text.RegularExpressions.Regex.Match(svg, @"<svg\b[^>]*>") is not { Success: true } root)
            return null;
        double? Length(string name) =>
            System.Text.RegularExpressions.Regex.Match(root.Value, $@"\s{name}\s*=\s*[""']\s*([\d.]+)\s*(?:px)?\s*[""']") is { Success: true } m
            && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        if (Length("width") is { } width && Length("height") is { } height)
            return ((int)Math.Round(width), (int)Math.Round(height));
        var box = System.Text.RegularExpressions.Regex.Match(root.Value, @"\sviewBox\s*=\s*[""']([^""']*)[""']");
        var numbers = box.Success ? box.Groups[1].Value.Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries) : [];
        return numbers.Length == 4
            && double.TryParse(numbers[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
            && double.TryParse(numbers[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) && w > 0 && h > 0
            ? ((int)Math.Round(w), (int)Math.Round(h)) : null;
    }

    static string? ImageExtension(byte[] bytes)
    {
        if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return ".png";
        if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ".jpg";
        if (bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
            return ".webp";
        var head = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 512)).TrimStart('﻿', ' ', '\r', '\n', '\t');
        return head.StartsWith("<svg") || head.StartsWith("<?xml") && head.Contains("<svg") ? ".svg" : null;
    }

    static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
