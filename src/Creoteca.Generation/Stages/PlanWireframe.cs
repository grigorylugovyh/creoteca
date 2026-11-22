using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Generation.Stages;

public static partial class PlanWireframe
{
    public const int Frames = 12;
    const double BackdropShare = 0.5;

    public static Composition Build(CreativeDirection direction, SiteFacts facts, RenderTarget target, string project)
    {
        var html = new StringBuilder();
        var js = new StringBuilder("Creative.timeline((tl) => {\n");
        foreach (var e in PlanLayout.Placed(direction))
        {
            var id = WebUtility.HtmlEncode(e.Id);
            if (e.Text is not null)
                html.Append($"<div data-id=\"{id}\" class=\"w-text\">{WebUtility.HtmlEncode(e.Text)}</div>\n");
            else if (Assets(e, facts) is { Count: > 0 } assets)
            {
                html.Append($"<div data-id=\"{id}\" class=\"w-photo\">");
                foreach (var asset in assets)
                {
                    var file = asset.File.StartsWith("assets/") ? asset.File : $"assets/{asset.File}";
                    var target_ = Path.Combine(project, file);
                    Directory.CreateDirectory(Path.GetDirectoryName(target_)!);
                    File.Copy(Path.Combine(facts.SnapshotDirectory, asset.File), target_, true);
                    html.Append($"<img src=\"{file}\" alt=\"\">");
                }
                html.Append("</div>\n");
            }
            else if (e.Box!.W * e.Box.H >= BackdropShare * target.Width * target.Height)
                html.Append($"<div data-id=\"{id}\" class=\"w-shape\"></div>\n");
            else
                html.Append($"<div data-id=\"{id}\" class=\"w-shape\"><span>{WebUtility.HtmlEncode(e.What)}</span></div>\n");

            var selector = $"[data-id=\"{e.Id}\"]";
            js.Append($"  tl.set('{selector}', {{ autoAlpha: {(e.Enter.At <= 0 ? 1 : 0)} }}, 0);\n");
            if (e.Enter.At > 0)
                js.Append($"  tl.set('{selector}', {{ autoAlpha: 1 }}, {N(e.Enter.At)});\n");
            foreach (var change in (e.Changes ?? []).Where(c => c.Box is not null))
            {
                var place = $"x: {N(change.Box!.X - e.Box!.X)}, y: {N(change.Box.Y - e.Box.Y)}, scaleX: {N(change.Box.W / e.Box.W)}, scaleY: {N(change.Box.H / e.Box.H)}, transformOrigin: '0 0'";
                if (change.Fade == true)
                    js.Append($"  tl.set('{selector}', {{ autoAlpha: 0 }}, {N(change.At)});\n  tl.set('{selector}', {{ {place}, autoAlpha: 1 }}, {N(change.At + (change.Duration ?? 0))});\n");
                else
                    js.Append($"  tl.set('{selector}', {{ {place} }}, {N(change.At)});\n");
            }
            foreach (var gap in e.Gaps ?? [])
                js.Append($"  tl.set('{selector}', {{ autoAlpha: 0 }}, {N(gap.From)});\n  tl.set('{selector}', {{ autoAlpha: 1 }}, {N(gap.To)});\n");
            if (e.Exit is { } exit)
                js.Append($"  tl.set('{selector}', {{ autoAlpha: 0 }}, {N(exit.At + exit.Duration)});\n");
        }
        js.Append($"  tl.set({{}}, {{}}, {N(target.Duration)});\n}});\n");
        var palette = direction.Palette;
        var css = $"#stage {{ background: {palette.Background}; color: {palette.Text}; }}\n"
            + $".w-shape {{ border: 3px dashed {palette.Accent}; background: color-mix(in srgb, {palette.Accent} 14%, transparent); display: flex; align-items: flex-start; justify-content: flex-start; text-align: left; padding: 10px; font: 500 22px/1.2 \"Inter\", sans-serif; color: {palette.Text}; overflow: hidden; }}\n"
            + $".w-photo {{ overflow: hidden; outline: 3px solid {palette.Accent}; display: flex; gap: 8px; }}\n.w-photo img {{ flex: 1 1 0; min-width: 0; height: 100%; object-fit: cover; display: block; }}\n"
            + PlanLayout.Css(direction);
        return new Composition(target.Format, target.Duration, html.ToString(), css, js.ToString());
    }

    public static async Task<byte[]> SheetAsync(CreativeDirection direction, SiteFacts facts, RenderTarget target, string project)
    {
        var composition = Build(direction, facts, target, project);
        await using var session = await PlayerSession.OpenCompositionAsync(composition, project, target);
        return await session.ContactSheetAsync(Times(target, direction.Storyboard), columns: 4, cellWidth: target.Width >= target.Height ? 360 : 270);
    }

    public static double[] Times(RenderTarget target) =>
        [.. Enumerable.Range(0, Frames).Select(i => Math.Round(i * (target.Duration - 0.5) / (Frames - 1), 1))];

    public static double[] Times(RenderTarget target, IReadOnlyList<StoryboardFrame>? beats)
    {
        if (beats is not { Count: > 0 } || beats.Any(b => b.Start is null || b.End is null || b.End <= b.Start))
            return Times(target);
        var last = target.Duration - 1.0 / target.Fps;
        var times = beats.SelectMany((b, i) =>
        {
            var (start, end) = (b.Start!.Value, b.End!.Value);
            double[] inside = [start + Math.Min(0.5, (end - start) / 4), (start + end) / 2, end - 0.1];
            return i < beats.Count - 1 ? [.. inside, end] : inside;
        });
        return [.. times.Select(t => Math.Round(Math.Min(Math.Max(t, 0), last), 1, MidpointRounding.AwayFromZero)).Distinct().Order()];
    }

    static List<SiteAsset> Assets(PlanElement e, SiteFacts facts) =>
        [.. AssetRef().Matches($"{e.What} {e.Place}").Select(m => m.Value).Distinct().Select(id => facts.Assets.FirstOrDefault(a => a.Id == id && a.Kind == "image")).OfType<SiteAsset>()];

    static string N(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\bimage-\d+\b")]
    private static partial Regex AssetRef();
}
