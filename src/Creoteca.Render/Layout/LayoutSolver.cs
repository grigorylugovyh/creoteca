using System.Net;
using System.Text;
using Creoteca.Render.Capture;

namespace Creoteca.Render.Layout;

public sealed record LayoutItem(string Id, IReadOnlyList<string> Steps, string? Text = null, string? Class = null, bool Bleed = false, string? AttachTo = null, double? MinFont = null, int? MaxLines = null, double? MaxWidth = null, bool Canvas = false, double? MinSide = null, double? GoalFont = null, double? Ratio = null);

public sealed record LayoutBox(string Id, string Step, double X, double Y, double Width, double Height, double FontSize, int Lines, bool Overflow, bool Settled = false);

public static class LayoutSolver
{
    public const string BaseCss = """
        .layout { position: absolute; inset: 0; container: frame / size; visibility: hidden; pointer-events: none; }
        .layout [data-slot] { position: relative; }
        .layout [data-slot]:where(:not(.canvas > *)) { margin: 0; }
        .layout .step { position: absolute; inset: 0; }
        .layout .bleed, .layout .canvas { position: absolute; inset: 0; }
        .layout .canvas > [data-slot] { flex-shrink: 0; }
        .layout .safe { position: absolute; left: var(--safe-x0); top: var(--safe-y0); width: calc(var(--safe-x1) - var(--safe-x0)); height: calc(var(--safe-y1) - var(--safe-y0)); }
        .layout .attached { position: absolute; }
        """;

    public static string Skeleton(IReadOnlyList<string> steps, IReadOnlyList<LayoutItem> items)
    {
        var html = new StringBuilder("<div class=\"layout\">");
        foreach (var step in steps)
        {
            var here = items.Where(i => i.Steps.Contains(step)).ToList();
            html.Append($"<section class=\"step {Encode(step)}\" data-step=\"{Encode(step)}\">");
            foreach (var item in here.Where(i => i.Bleed))
                Slot(html, item, here);
            var flowing = here.Where(i => !i.Bleed && (i.AttachTo is null || here.All(p => p.Id != i.AttachTo))).ToList();
            if (flowing.Any(i => i.Canvas))
            {
                html.Append("<div class=\"canvas\">");
                foreach (var item in flowing.Where(i => i.Canvas))
                    Slot(html, item, here);
                html.Append("</div>");
            }
            html.Append("<div class=\"safe\">");
            foreach (var item in flowing.Where(i => !i.Canvas))
                Slot(html, item, here);
            html.Append("</div></section>");
        }
        return html.Append("</div>").ToString();
    }

    public static async Task<IReadOnlyList<LayoutBox>> SolveAsync(PlayerSession session, IReadOnlyList<string> steps, IReadOnlyList<LayoutItem> items, string css) =>
        await session.LayoutAsync(Skeleton(steps, items), BaseCss + "\n" + css);

    static void Slot(StringBuilder html, LayoutItem item, IReadOnlyList<LayoutItem> here)
    {
        var classes = string.Join(' ', new[] { item.Bleed ? "bleed" : null, item.AttachTo is not null ? "attached" : null, item.Class }.OfType<string>());
        var limits = (item.MinFont is { } min ? $" data-min-font=\"{min.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"" : "") + (item.MaxLines is { } max ? $" data-max-lines=\"{max}\"" : "") + (item.MaxWidth is { } width ? $" data-max-width=\"{width.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"" : "") + (item.MinSide is { } side ? $" data-min-side=\"{side.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"" : "") + (item.GoalFont is { } goal ? $" data-goal-font=\"{goal.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"" : "");
        var ratio = item.Ratio is { } r ? $" style=\"aspect-ratio: {r.ToString(System.Globalization.CultureInfo.InvariantCulture)} !important\"" : "";
        html.Append($"<div data-slot=\"{Encode(item.Id)}\"{(classes.Length > 0 ? $" class=\"{Encode(classes)}\"" : "")}{limits}{ratio}>");
        if (item.Text is not null)
            html.Append(Encode(item.Text));
        foreach (var child in here.Where(i => i.AttachTo == item.Id))
            Slot(html, child, here);
        html.Append("</div>");
    }

    static string Encode(string text) => WebUtility.HtmlEncode(text);
}
