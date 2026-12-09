using System.Globalization;
using System.Text.RegularExpressions;
using Creoteca.Render.Capture;
using Creoteca.Render.Layout;
using Creoteca.Render.Model;

namespace Creoteca.Generation.Stages;

public static partial class AdaptivePlan
{
    public const double MoveSeconds = 0.8;
    const double MaxPixels = 8;
    const double Moved = 1;

    public static List<string> CssErrors(string css)
    {
        var errors = new List<string>();
        foreach (Match m in Pixels().Matches(css))
            if (Math.Abs(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) > MaxPixels)
                errors.Add($"/layout: \"{m.Value}\" — the layout works for any frame, so sizes, gaps and fonts are in cqw, cqh, % or em; px only for borders up to {MaxPixels}px");
        if (Position().IsMatch(css))
            errors.Add("/layout: \"position\" is set by code: content flows inside .safe, a background is bleed, a mark on another element is attachTo; arrange with flex, grid, gap, padding and margin");
        return errors;
    }

    public static string FontCss(DirectionFonts fonts) =>
        $".layout .f-heading {{ font-family: \"{fonts.Heading}\", sans-serif; font-weight: {PlanGeometry.HeadingWeight}; line-height: {N(PlanGeometry.LineHeight)}; }}\n" +
        $".layout .f-body {{ font-family: \"{fonts.Body}\", sans-serif; font-weight: {PlanGeometry.BodyWeight}; line-height: {N(PlanGeometry.LineHeight)}; }}\n" +
        $".layout .f-figure {{ font-family: \"{fonts.Figure ?? DirectionStage.DefaultFigureFont}\", sans-serif; font-weight: {PlanGeometry.HeadingWeight}; line-height: {N(PlanGeometry.LineHeight)}; }}\n";

    public static List<string> Steps(PlanElement e, IReadOnlyList<StoryboardFrame> beats, double duration)
    {
        var from = e.Enter.At;
        var to = e.Exit?.At ?? duration;
        var steps = beats.Where(b => b is { Start: not null, End: not null } && Math.Min(b.End!.Value, to) - Math.Max(b.Start!.Value, from) > 0.05).Select(b => b.StepId).ToList();
        if (steps.Count == 0 && beats.FirstOrDefault(b => b.Start <= from && from < b.End) is { } home)
            steps.Add(home.StepId);
        return steps;
    }

    public static List<LayoutItem> Items(CreativeDirection direction, RenderTarget target, IReadOnlyDictionary<string, double?>? canvas = null) =>
        [.. direction.Elements!.Select(e => new LayoutItem(e.Id, Steps(e, direction.Storyboard, target.Duration), e.Text, e.Text is null ? null : FontClass(e), e.Bleed == true, e.AttachTo,
            e.Text is null ? null : Math.Ceiling(PlanGeometry.MinimumFont(e, target) * 10) / 10, e.Text is null ? null : e.MaxLines, e.MaxWidth,
            canvas?.ContainsKey(e.Id) == true, canvas?.GetValueOrDefault(e.Id), e.Text is null ? null : Math.Round(TextGuide.Goal(e, target), 1), e.Text is null ? e.Ratio : null))];

    public sealed record Frame(RenderTarget Target, CreativeDirection Placed, Dictionary<string, IReadOnlyDictionary<string, GeometryBox>> Geometry);

    public static async Task<(CreativeDirection Placed, List<string> Errors, Dictionary<string, IReadOnlyDictionary<string, GeometryBox>> Geometry)> PlaceAsync(PlayerSession session, CreativeDirection direction, RenderTarget target, IReadOnlyDictionary<string, double?>? canvas = null)
    {
        var steps = direction.Storyboard.Select(b => b.StepId).ToList();
        var items = Items(direction, target, canvas);
        var boxes = await LayoutSolver.SolveAsync(session, steps, items, FontCss(direction.Fonts) + direction.Layout);
        var errors = new List<string>();
        var placed = new List<PlanElement>();
        var geometry = new Dictionary<string, IReadOnlyDictionary<string, GeometryBox>>();
        for (var k = 0; k < direction.Elements!.Count; k++)
        {
            var e = direction.Elements[k];
            var own = items[k].Steps.Select(s => boxes.FirstOrDefault(b => b.Id == e.Id && b.Step == s)).OfType<LayoutBox>().ToList();
            if (own.Count == 0)
            {
                errors.Add($"[{target.Format}] /elements/{k}: #{e.Id} has no place in the layout; it is on screen from {N(e.Enter.At)} s, give it a slot in that step");
                placed.Add(e);
                continue;
            }
            foreach (var box in own.Where(b => b.Width < 1 || b.Height < 1))
                errors.Add($"[{target.Format}] /elements/{k}: #{e.Id} has no size in {box.Step} ({N(box.Width)}×{N(box.Height)} px), so it would be invisible; give its slot a width and a height or aspect-ratio in that step");
            foreach (var box in own.Where(b => e.Text is not null && (b.Overflow || e.MaxLines is { } max && b.Lines > max && !b.Settled)))
                errors.Add($"[{target.Format}] /elements/{k}: #{e.Id} \"{e.Text}\" does not fit its slot in {box.Step}: {box.Lines} lines at {N(box.FontSize)} px in {N(box.Width)}×{N(box.Height)} px{(e.MaxLines is { } m ? $", maxLines {m}" : "")}; change the layout: a wider slot, a smaller font-size or more lines");
            geometry[e.Id] = own.ToDictionary(b => b.Step, b => new GeometryBox(Math.Round(b.X, 1), Math.Round(b.Y, 1), Math.Round(b.Width, 1), Math.Round(b.Height, 1)));
            var changes = (e.Changes ?? []).Where(c => c.Box is null).ToList();
            for (var i = 1; i < own.Count; i++)
                if (Differs(own[i - 1], own[i]) && direction.Storyboard.FirstOrDefault(b => b.StepId == own[i].Step)?.Start is { } at)
                    changes.Add(Move(at, own[i].Step, Box(own[i - 1]), Box(own[i]), target));
            placed.Add(e with
            {
                Box = Box(own[0]),
                FontSize = e.Text is null ? null : own[0].FontSize,
                Changes = [.. changes.OrderBy(c => c.At)],
                Enter = Scale(e.Enter, target),
                Exit = e.Exit is { } exit ? Scale(exit, target) : null,
            });
        }
        return (direction with { Elements = placed }, errors, geometry);
    }

    public static PlanChange Move(double at, string step, PlanBox from, PlanBox to, RenderTarget target) =>
        PlanGeometry.MoveSeconds(from, to, target) > MoveSeconds
            ? new PlanChange(at, $"растворяется и проявляется в раскладке шага {step}, без пролёта через кадр", to, MoveSeconds, true)
            : new PlanChange(at, $"переезжает в раскладку шага {step}", to, MoveSeconds);

    public static async Task<Frame> SolveAsync(CreativeDirection direction, RenderTarget target, string assetRoot)
    {
        await using var session = await PlayerSession.OpenCompositionAsync(new Composition(target.Format, target.Duration, "", "", "Creative.timeline(() => {});"), assetRoot, target);
        var (placed, _, geometry) = await PlaceAsync(session, direction, target);
        return new(target, placed with { Elements = PlanGeometry.Repair(placed.Elements!, target, []) }, geometry);
    }

    public const double MinFill = 0.5;

    public static IEnumerable<(string Step, double Fill)> Fill(CreativeDirection direction, RenderTarget target, IReadOnlyDictionary<string, IReadOnlyDictionary<string, GeometryBox>> geometry)
    {
        var safe = target.Width * (1 - target.SafeInsets.Left - target.SafeInsets.Right) * target.Height * (1 - target.SafeInsets.Top - target.SafeInsets.Bottom);
        var content = direction.Elements!.Where(e => e.Bleed != true).Select(e => e.Id).ToHashSet();
        foreach (var beat in direction.Storyboard)
        {
            var boxes = geometry.Where(g => content.Contains(g.Key) && g.Value.ContainsKey(beat.StepId)).Select(g => g.Value[beat.StepId]).Where(b => b.W > 0 && b.H > 0).ToList();
            if (boxes.Count == 0)
                continue;
            var width = boxes.Max(b => b.X + b.W) - boxes.Min(b => b.X);
            var height = boxes.Max(b => b.Y + b.H) - boxes.Min(b => b.Y);
            yield return (beat.StepId, Math.Min(1, width * height / safe));
        }
    }

    const double Tolerance = 0.04;
    const double ArrivalMargin = 0.25;
    const double SizeTolerance = 0.25;

    public static async Task<List<string>> CheckGeometryAsync(PlayerSession session, CreativeDirection direction, Frame frame)
    {
        var errors = new List<string>();
        var target = frame.Target;
        foreach (var e in direction.Elements!.Where(e => e.Bleed != true))
        {
            if (!frame.Geometry.TryGetValue(e.Id, out var steps))
                continue;
            var first = true;
            foreach (var (step, box) in steps)
            {
                var beat = direction.Storyboard.FirstOrDefault(b => b.StepId == step);
                var until = Math.Min(e.Exit?.At ?? target.Duration, beat?.End ?? target.Duration) - 0.05;
                var settled = Math.Max(Math.Max(e.Enter.At + e.Enter.Duration, first ? 0 : (beat?.Start ?? 0) + MoveSeconds) + 0.15, until - ArrivalMargin);
                first = false;
                if (settled > until || (e.Gaps ?? []).Any(g => g.From <= settled && settled <= g.To))
                    continue;
                if (await session.RectAsync(e.Id, settled) is not { } at)
                    continue;
                var off = Math.Abs(at.X + at.Width / 2 - (box.X + box.W / 2)) > Tolerance * target.Width || Math.Abs(at.Y + at.Height / 2 - (box.Y + box.H / 2)) > Tolerance * target.Height;
                var resized = box.W > 0 && box.H > 0 && (Math.Abs(at.Width / box.W - 1) > SizeTolerance || Math.Abs(at.Height / box.H - 1) > SizeTolerance);
                if (off || resized)
                    errors.Add($"[{target.Format}] #{e.Id}: layout.box in {step} at {N(settled)} s it stands at x {N(at.X)}, y {N(at.Y)}, {N(at.Width)}×{N(at.Height)} px, the layout of {target.Format} puts it at x {N(box.X)}, y {N(box.Y)}, {N(box.W)}×{N(box.H)} px; the same code plays every format, so move it with ctx.to('{e.Id}', '{step}') and write no pixel positions");
            }
        }
        return errors;
    }

    static PlanMove Scale(PlanMove move, RenderTarget target) =>
        move with { Dx = move.Dx is { } dx ? dx * target.Width : null, Dy = move.Dy is { } dy ? dy * target.Height : null };

    static string FontClass(PlanElement e) => e.Font switch { "body" => "f-body", "figure" => "f-figure", _ => "f-heading" };

    static PlanBox Box(LayoutBox b) => new(Math.Round(b.X, 1), Math.Round(b.Y, 1), Math.Round(b.Width, 1), Math.Round(b.Height, 1));

    static bool Differs(LayoutBox a, LayoutBox b) =>
        Math.Abs(a.X - b.X) > Moved || Math.Abs(a.Y - b.Y) > Moved || Math.Abs(a.Width - b.Width) > Moved || Math.Abs(a.Height - b.Height) > Moved;

    static string N(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"(-?\d+(?:\.\d+)?)px\b")]
    private static partial Regex Pixels();

    [GeneratedRegex(@"(?<![-\w])position\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex Position();
}
