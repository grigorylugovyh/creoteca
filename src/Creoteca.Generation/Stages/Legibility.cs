using System.Globalization;
using System.Text;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public static class Legibility
{
    public const double Every = 0.5;

    public static async Task<Composition> RepairAsync(Composition composition, RenderTarget target, string assetRoot, DirectionPalette palette, List<string> notes)
    {
        var behind = new Dictionary<string, List<double>>();
        var own = new Dictionary<string, (double Luminance, string Scene, string Align)>();
        await using (var session = await PlayerSession.OpenCompositionAsync(composition, assetRoot, target))
        {
            for (var time = Every / 2; time < target.Duration; time += Every)
            {
                var shown = (await session.InspectAsync(time)).Where(t => t.Id is not null && t.Opacity >= 0.95 && t.Luminance is not null).ToList();
                if (shown.Count == 0)
                    continue;
                var parts = shown.Select(t => (t.Parts is { Count: > 0 } p ? p : [new TextPart(t.Text, t.X, t.Y, t.Width, t.Height, t.Luminance, t.FontSize)]).SelectMany(Cells).ToList()).ToList();
                var backgrounds = await session.BackgroundLuminanceAsync(await session.CaptureWithoutTextAsync(time), [.. parts.SelectMany(p => p)]);
                var offset = 0;
                for (var k = 0; k < shown.Count; k++)
                {
                    var id = shown[k].Id!;
                    if (!behind.TryGetValue(id, out var list))
                        behind[id] = list = [];
                    list.AddRange(backgrounds.Skip(offset).Take(parts[k].Count).OfType<double>());
                    offset += parts[k].Count;
                    if (!own.ContainsKey(id))
                    {
                        var where = await session.EvaluateAsync<string[]>($"() => {{ const el = document.querySelector('[data-id=\"{id}\"] > .el') ?? document.querySelector('[data-id=\"{id}\"]'); return [el.closest('[data-scene]')?.dataset.scene ?? '', getComputedStyle(el).textAlign]; }}");
                        own[id] = (shown[k].Luminance!.Value, where[0], where[1]);
                    }
                }
            }
        }

        var colors = new[] { palette.Text, palette.Background, palette.Accent }.Concat(palette.Extra ?? []).Where(c => c.Length == 7 && c[0] == '#').Distinct().ToList();
        var css = new StringBuilder();
        foreach (var (id, backgrounds) in behind.Where(b => b.Value.Count > 0))
        {
            var (luminance, scene, align) = own[id];
            var now = backgrounds.Min(b => Contrast(luminance, b));
            if (now >= HardRules.MinContrast)
                continue;
            var selector = $"[data-scene=\"{scene}\"] [data-id=\"{id}\"] > .el";
            var best = colors.Select(c => (Color: c, Ratio: backgrounds.Min(b => Contrast(QualityRules.Luminance(c), b)))).MaxBy(c => c.Ratio);
            if (best.Ratio >= HardRules.MinContrast)
            {
                css.Append($"{selector} {{ color: {best.Color} !important; }}\n");
                notes.Add($"#{id}: color {best.Color} instead of contrast {N(now)}:1 with what is behind it");
                continue;
            }
            var plate = colors.FirstOrDefault(c => Contrast(luminance, QualityRules.Luminance(c)) >= HardRules.MinContrast)
                ?? colors.Append("#000000").Append("#FFFFFF").MaxBy(c => Contrast(luminance, QualityRules.Luminance(c)))!;
            var text = Contrast(luminance, QualityRules.Luminance(plate)) >= HardRules.MinContrast ? null
                : new[] { "#000000", "#FFFFFF" }.MaxBy(c => Contrast(QualityRules.Luminance(c), QualityRules.Luminance(plate)));
            var margin = align switch { "center" => "0 auto", "right" or "end" => "0 0 0 auto", _ => "0" };
            css.Append($"{selector} {{ width: fit-content !important; margin: {margin} !important; background: {plate} !important; box-shadow: 0 0 0 0.15em {plate} !important;{(text is null ? "" : $" color: {text} !important;")} }}\n");
            notes.Add($"#{id}: on a {plate} plate, no palette color reads on what is behind it (contrast {N(now)}:1)");
        }
        return css.Length == 0 ? composition : composition with { Css = composition.Css + css };
    }

    public const int Columns = 4;

    static IEnumerable<TextPart> Cells(TextPart part)
    {
        var rows = Math.Max(1, (int)Math.Round(part.Height / Math.Max(1, part.FontSize * 1.15)));
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < Columns; column++)
                yield return part with { X = part.X + part.Width * column / Columns, Y = part.Y + part.Height * row / rows, Width = part.Width / Columns, Height = part.Height / rows };
    }

    static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    static string N(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);
}
