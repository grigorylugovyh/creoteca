using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Creoteca.Generation.Ingest;

public sealed record ScreenedAsset(SiteAsset Asset, string? Reason, byte[]? Preview, int? Colors = null, double? Sharpness = null, string? Backdrop = null);

public static partial class AssetScreen
{
    public const int PreviewSide = 512;
    const int MinColors = 12;
    const double MinSharpness = 30;

    const string AnalyzeScript = """
        async ({ src, analyze, side }) => {
          const img = new Image();
          img.src = src;
          try { await img.decode(); } catch { return { loaded: false }; }
          const w = img.naturalWidth, h = img.naturalHeight;
          if (!w || !h) return { loaded: false };
          const scale = Math.min(1, side / Math.max(w, h));
          const cw = Math.max(1, Math.round(w * scale)), ch = Math.max(1, Math.round(h * scale));
          const canvas = document.createElement('canvas');
          canvas.width = cw;
          canvas.height = ch;
          const g = canvas.getContext('2d', { willReadFrequently: true });
          g.fillStyle = '#fff';
          g.fillRect(0, 0, cw, ch);
          g.drawImage(img, 0, 0, cw, ch);
          const preview = canvas.toDataURL('image/jpeg', 0.85);
          if (!analyze) return { loaded: true, preview };
          const data = g.getImageData(0, 0, cw, ch).data;
          const n = cw * ch, gray = new Float32Array(n), bins = new Map();
          for (let i = 0; i < n; i++) {
            const r = data[i * 4], gr = data[i * 4 + 1], b = data[i * 4 + 2];
            gray[i] = 0.299 * r + 0.587 * gr + 0.114 * b;
            const key = (r >> 4) << 8 | (gr >> 4) << 4 | (b >> 4);
            bins.set(key, (bins.get(key) ?? 0) + 1);
          }
          const colors = [...bins.values()].filter(c => c >= n * 0.001).length;
          let edge = 0, white = 0;
          for (let y = 0; y < ch; y++)
            for (let x = 0; x < cw; x++) {
              if (x > cw * 0.03 && x < cw * 0.97 && y > ch * 0.03 && y < ch * 0.97) continue;
              const i = (y * cw + x) * 4;
              edge++;
              if (data[i] >= 240 && data[i + 1] >= 240 && data[i + 2] >= 240) white++;
            }
          const lap = [];
          for (let y = 1; y < ch - 1; y++)
            for (let x = 1; x < cw - 1; x++) {
              const i = y * cw + x;
              if (Math.hypot(gray[i + 1] - gray[i - 1], gray[i + cw] - gray[i - cw]) < 20) continue;
              lap.push(Math.abs(4 * gray[i] - gray[i - 1] - gray[i + 1] - gray[i - cw] - gray[i + cw]));
            }
          lap.sort((a, b) => a - b);
          return { loaded: true, preview, colors, sharpness: lap.length ? lap[Math.floor(lap.length * 0.9)] : 0, white: edge > 0 && white / edge >= 0.9 };
        }
        """;

    public static async Task<IReadOnlyList<ScreenedAsset>> ScreenAsync(string directory, IReadOnlyList<SiteAsset> assets)
    {
        if (!assets.Any(a => a.Kind != "video"))
            return [.. assets.Select(a => new ScreenedAsset(a, null, null))];

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        var result = new List<ScreenedAsset>();
        foreach (var asset in assets)
        {
            if (asset.Kind == "video")
            {
                result.Add(new ScreenedAsset(asset, null, null));
                continue;
            }
            var path = Path.Combine(directory, asset.File);
            if (!File.Exists(path))
            {
                result.Add(new ScreenedAsset(asset, "not loaded: file is missing", null));
                continue;
            }
            var src = $"data:{Mime(path)};base64,{Convert.ToBase64String(await File.ReadAllBytesAsync(path))}";
            var analyze = asset.Kind == "image" && asset.Role != "logo";
            var info = await page.EvaluateAsync<JsonElement>(AnalyzeScript, new { src, analyze, side = PreviewSide });
            if (!info.GetProperty("loaded").GetBoolean())
            {
                result.Add(new ScreenedAsset(asset, "not loaded: the browser cannot decode the image", null));
                continue;
            }
            var preview = Convert.FromBase64String(info.GetProperty("preview").GetString()!.Split(',')[1]);
            if (!analyze)
            {
                result.Add(new ScreenedAsset(asset, null, preview));
                continue;
            }
            var colors = info.GetProperty("colors").GetInt32();
            var sharpness = info.GetProperty("sharpness").GetDouble();
            var reason = colors < MinColors ? $"blank: {colors} colors, at least {MinColors} needed"
                : sharpness < MinSharpness ? $"blurry: sharpness {sharpness.ToString("0.0", CultureInfo.InvariantCulture)}, at least {MinSharpness} needed"
                : null;
            result.Add(new ScreenedAsset(asset, reason, preview, colors, sharpness, info.GetProperty("white").GetBoolean() ? "white" : null));
        }
        return result;
    }

    public static bool IsPlaceholder(string url) => Placeholder().IsMatch(Path.GetFileName(new Uri(url).AbsolutePath));

    static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        _ => "image/jpeg",
    };

    [GeneratedRegex(@"placeholder|no[-_]?(image|photo|img)|default[-_]?(image|photo|img)|image[-_]?not[-_]?found", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();
}
