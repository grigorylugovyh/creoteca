using System.Globalization;
using Creoteca.Render.Capture;

namespace Creoteca.Generation.Stages;

public static class PlanGeometry
{
    public const double LineHeight = Creoteca.Render.Validation.HardRules.LineHeight;
    public const int HeadingWeight = 700;
    public const int BodyWeight = 400;
    const double Tolerance = 2;
    const double OverlapTolerance = 4;
    const double MaxSpeed = Creoteca.Render.Validation.HardRules.MaxSpeed / Creoteca.Render.Validation.HardRules.EasePeak;
    const double MaxZoom = Creoteca.Render.Validation.HardRules.MaxZoom / Creoteca.Render.Validation.HardRules.EasePeak;
    const double MinFont = Creoteca.Render.Validation.HardRules.MinFont;
    const double MinKickerFont = Creoteca.Render.Validation.HardRules.MinKickerFont;
    const double MinOfferFont = Creoteca.Render.Validation.HardRules.MinOfferFont;
    const double VisibleShare = 0.3;
    const double TransitionLead = 0.5;
    const double MoveStep = 0.1;
    const double MaxNudge = 12;

    public static bool Placed(IReadOnlyList<PlanElement> elements) => elements.Count > 0 && elements.All(e => e.Box is not null);

    public static string Family(PlanElement e, DirectionFonts fonts) =>
        e.Font switch { "body" => fonts.Body, "figure" => fonts.Figure ?? DirectionStage.DefaultFigureFont, _ => fonts.Heading };

    public static int Weight(PlanElement e) => e.Font == "body" ? BodyWeight : HeadingWeight;

    public static double MinimumFont(PlanElement e, RenderTarget target) =>
        (e.Role == "kicker" && !(e.Text ?? "").Any(char.IsDigit) ? MinKickerFont : e.Role == "offer" ? MinOfferFont : MinFont) * target.Width / 1080.0;

    public static List<PlanElement> Repair(IReadOnlyList<PlanElement> elements, RenderTarget target, List<string> notes)
    {
        var repaired = new List<PlanElement>();
        foreach (var e in elements)
        {
            var box = e.Box!;
            var changes = (e.Changes ?? []).ToList();
            var from = box;
            for (var i = 0; i < changes.Count; i++)
            {
                if (changes[i].Box is not { } to)
                    continue;
                var distance = Math.Sqrt(Math.Pow(Cx(to) - Cx(from), 2) + Math.Pow(Cy(to) - Cy(from), 2));
                var zoom = Math.Abs(Math.Log(to.W * to.H / (from.W * from.H))) / 2;
                var need = Need(distance, zoom, target);
                if (changes[i].Fade != true && (changes[i].Duration ?? 0) < need)
                    changes[i] = changes[i] with { Duration = need };
                from = to;
            }
            var next = e with { Box = box, Changes = e.Changes is null && changes.Count == 0 ? e.Changes : changes, Enter = Slow(e.Enter, target), Exit = e.Exit is { } exit ? Slow(exit, target) : null };
            if (next.Box != e.Box || next.Enter != e.Enter || next.Exit != e.Exit || !(next.Changes ?? []).SequenceEqual(e.Changes ?? []))
                notes.Add($"#{e.Id}: slowed down to the platform limits");
            repaired.Add(next);
        }
        Untangle(repaired, target, notes);
        Lift(repaired, target, notes);
        return repaired;
    }

    static void Lift(List<PlanElement> elements, RenderTarget target, List<string> notes)
    {
        for (var round = 0; round < elements.Count; round++)
        {
            var covered = Clashes(elements, target, target.Duration).FirstOrDefault(c => elements[c.B].Text is null && !Small(elements[c.B], target));
            if (covered == default)
                return;
            var (text, shape) = (elements[covered.A], elements[covered.B]);
            elements[covered.A] = text with { Layer = (shape.Layer ?? 0) + 1 };
            notes.Add($"#{text.Id}: lifted above #{shape.Id}, which covered it");
        }
    }

    static void Untangle(List<PlanElement> elements, RenderTarget target, List<string> notes)
    {
        var duration = target.Duration;
        for (var round = 0; round < elements.Count * 2; round++)
        {
            var moved = false;
            foreach (var (ka, kb, at) in Clashes(elements, target, duration))
            {
                foreach (var (leave, arrive) in new[] { (ka, kb), (kb, ka) })
                    if (elements[leave].Exit is { } exit && at >= exit.At - TransitionLead && Delay(elements, arrive, exit, notes))
                    {
                        moved = true;
                        break;
                    }
                if (!moved && (Fade(elements, ka, at, notes) || Fade(elements, kb, at, notes)))
                    moved = true;
                var (late, early) = elements[ka].Enter.At >= elements[kb].Enter.At ? (ka, kb) : (kb, ka);
                if (!moved && Nudge(elements, late, early, at, target, notes))
                    moved = true;
                if (moved)
                    break;
            }
            if (!moved)
                return;
        }
    }

    static bool Fade(List<PlanElement> elements, int k, double at, List<string> notes)
    {
        var e = elements[k];
        var changes = (e.Changes ?? []).ToList();
        var i = changes.FindIndex(c => c.Box is not null && c.Fade != true && at >= c.At - 1e-9 && at < c.At + (c.Duration ?? 0));
        if (i < 0)
            return false;
        changes[i] = changes[i] with { Fade = true };
        elements[k] = e with { Changes = changes };
        notes.Add($"#{e.Id}: fades into its new place at {N(changes[i].At)} s instead of passing through another text");
        return true;
    }

    static bool Nudge(List<PlanElement> elements, int k, int other, double at, RenderTarget target, List<string> notes)
    {
        var e = elements[k];
        if ((e.Changes ?? []).Any(c => c.Box is not null) || Shown(elements[other], target.Duration).Where(s => s.From <= at + 0.05 && s.To > at).Select(s => s.Box).FirstOrDefault() is not { } fixedBox)
            return false;
        var box = e.Box!;
        var dx = Math.Min(box.X + box.W, fixedBox.X + fixedBox.W) - Math.Max(box.X, fixedBox.X);
        var dy = Math.Min(box.Y + box.H, fixedBox.Y + fixedBox.H) - Math.Max(box.Y, fixedBox.Y);
        if (Math.Min(dx, dy) > MaxNudge)
            return false;
        var moved = dy <= dx
            ? box with { Y = box.Y + (box.Y + box.H / 2 < fixedBox.Y + fixedBox.H / 2 ? -(dy + 2) : dy + 2) }
            : box with { X = box.X + (box.X + box.W / 2 < fixedBox.X + fixedBox.W / 2 ? -(dx + 2) : dx + 2) };
        var safe = (Left: target.Width * target.SafeInsets.Left, Top: target.Height * target.SafeInsets.Top, Right: target.Width * (1 - target.SafeInsets.Right), Bottom: target.Height * (1 - target.SafeInsets.Bottom));
        if (e.Text is not null && Outside(moved, safe, e.Role != "ticker"))
            return false;
        elements[k] = e with { Box = moved };
        notes.Add($"#{e.Id}: moved {N(Math.Abs(moved.X - box.X) + Math.Abs(moved.Y - box.Y))} px off #{elements[other].Id}");
        return true;
    }

    static bool Delay(List<PlanElement> elements, int k, PlanMove leaving, List<string> notes)
    {
        var e = elements[k];
        var from = leaving.At - TransitionLead;
        var end = Math.Ceiling((leaving.At + leaving.Duration) * 10) / 10;
        var changes = (e.Changes ?? []).ToList();
        if (e.Enter.At >= from && e.Enter.At < end && changes.All(c => c.At >= end) && (e.Exit is null || e.Exit.At > end))
        {
            elements[k] = e with { Enter = e.Enter with { At = end } };
            notes.Add($"#{e.Id}: enters at {N(end)} s, after the text in its place has left");
            return true;
        }
        var i = changes.FindIndex(c => c.Box is not null && c.At >= from && c.At < end);
        if (i < 0)
            return false;
        var done = end + (changes[i].Duration ?? 0);
        if (i + 1 < changes.Count && changes[i + 1].At < done || e.Exit is { } exit && exit.At < done)
            return false;
        changes[i] = changes[i] with { At = end };
        elements[k] = e with { Changes = changes };
        notes.Add($"#{e.Id}: moves at {N(end)} s, after the text in its way has left");
        return true;
    }

    public static HashSet<string> SmallOverText(IReadOnlyList<PlanElement> elements, RenderTarget target, double duration) =>
        [.. Clashes(elements, target, duration).Select(c => elements[c.B]).Where(b => b.Text is null && Small(b, target)).Select(b => b.Id)];

    public const double LeastInFrame = 0.25;

    public static HashSet<string> OutsideFrame(IReadOnlyList<PlanElement> elements, RenderTarget target) =>
        [.. elements.Where(e => e.Text is null && e.Bleed != true && new[] { e.Box }.Concat((e.Changes ?? []).Select(c => c.Box)).OfType<PlanBox>()
            .Any(b => b.W * b.H > 0 && Math.Max(0, Math.Min(b.X + b.W, target.Width) - Math.Max(b.X, 0)) * Math.Max(0, Math.Min(b.Y + b.H, target.Height) - Math.Max(b.Y, 0)) < LeastInFrame * b.W * b.H)).Select(e => e.Id)];

    static bool Small(PlanElement e, RenderTarget target) =>
        e.Text is null && e.Bleed != true && (e.MaxWidth is not null || e.Box is { } b && b.W * b.H < Creoteca.Render.Validation.HardRules.SmallPicture * target.Width * target.Height);

    static IEnumerable<(int A, int B, double At)> Clashes(IReadOnlyList<PlanElement> elements, RenderTarget target, double duration)
    {
        var shown = elements.Select((e, k) => (e, k)).ToList();
        foreach (var (a, ka) in shown.Where(x => x.e.Text is not null))
            foreach (var (b, kb) in shown.Where(x => x.k != ka))
            {
                if (b.Text is not null && kb < ka)
                    continue;
                if (b.Text is null && (b.Highlights == a.Id || a.AttachTo == b.Id || b.AttachTo == a.Id || !Small(b, target) && (b.Layer ?? 0) <= (a.Layer ?? 0)))
                    continue;
                var clash = Segments(a, duration).SelectMany(sa => Segments(b, duration).Where(sb => Math.Min(sa.To, sb.To) - Math.Max(sa.From, sb.From) > 0.05 && Intersect(sa.Box, sb.Box)).Select(sb => Math.Max(sa.From, sb.From))).Order().FirstOrDefault(-1);
                if (clash >= 0)
                    yield return (ka, kb, clash);
            }
    }

    static PlanMove Slow(PlanMove move, RenderTarget target)
    {
        var need = Need(Math.Sqrt(Math.Pow(move.Dx ?? 0, 2) + Math.Pow(move.Dy ?? 0, 2)), move.Scale is { } scale && scale > 0 ? Math.Abs(Math.Log(scale)) : 0, target);
        return move.Duration < need ? move with { Duration = need } : move;
    }

    public static double MoveSeconds(PlanBox from, PlanBox to, RenderTarget target) =>
        Need(Math.Sqrt(Math.Pow(Cx(to) - Cx(from), 2) + Math.Pow(Cy(to) - Cy(from), 2)), Math.Abs(Math.Log(to.W * to.H / (from.W * from.H))) / 2, target);

    static double Need(double distance, double zoom, RenderTarget target)
    {
        var seconds = Math.Max(distance > 1 ? distance / (MaxSpeed * target.Height) : 0, zoom > 0.01 ? zoom / MaxZoom : 0);
        return seconds <= 0 ? 0 : Math.Ceiling(seconds * 10) / 10;
    }

    public static List<string> Check(IReadOnlyList<PlanElement> elements, RenderTarget target, int duration)
    {
        var errors = new List<string>();
        var safe = (Left: target.Width * target.SafeInsets.Left, Top: target.Height * target.SafeInsets.Top, Right: target.Width * (1 - target.SafeInsets.Right), Bottom: target.Height * (1 - target.SafeInsets.Bottom));
        var scale = target.Width / 1080.0;
        for (var k = 0; k < elements.Count; k++)
        {
            var e = elements[k];
            var path = $"/elements/{k}";
            if (e.Text is not null)
            {
                foreach (var (_, _, box) in Segments(e, duration).Where(s => Outside(s.Box, safe, e.Role != "ticker")).Take(1))
                    errors.Add($"{path}/box: #{e.Id} \"{e.Text}\" is at x {N(box.X)}–{N(box.X + box.W)}, y {N(box.Y)}–{N(box.Y + box.H)}; text stays inside the safe zone x {N(safe.Left)}–{N(safe.Right)}, y {N(safe.Top)}–{N(safe.Bottom)}: the step's content does not fit the zone, make the step's content smaller in this format or show less in it");
                var minimum = MinimumFont(e, target);
                if (e.FontSize is not { } size || size < minimum - 0.5)
                    errors.Add($"{path}/fontSize: #{e.Id} is {N(e.FontSize ?? 0)} px, text must be at least {N(minimum)} px to be read on a phone; raise its font-size in the layout");
            }
            CheckMove(e.Enter, e.Box!, $"{path}/enter", target, errors);
            if (e.Exit is { } exit)
                CheckMove(exit, e.Box!, $"{path}/exit", target, errors);
            var from = e.Box!;
            var changes = e.Changes ?? [];
            for (var i = 0; i < changes.Count; i++)
            {
                if (changes[i].Box is not { } to)
                    continue;
                if (changes[i].Fade == true)
                {
                    from = to;
                    continue;
                }
                var seconds = changes[i].Duration ?? 0;
                var distance = Math.Sqrt(Math.Pow(Cx(to) - Cx(from), 2) + Math.Pow(Cy(to) - Cy(from), 2));
                var zoom = Math.Abs(Math.Log(to.W * to.H / (from.W * from.H))) / 2;
                if (distance > 1 && (seconds <= 0 || distance / seconds / target.Height > MaxSpeed))
                    errors.Add($"{path}/changes/{i}: #{e.Id} moves {N(distance)} px in {N(seconds)} s, {(seconds <= 0 ? "instantly" : $"{(distance / seconds / target.Height).ToString("0.00", CultureInfo.InvariantCulture)} frame heights per second")}; the limit is {MaxSpeed} frame heights per second: move it over a longer time");
                if (zoom > 0.01 && (seconds <= 0 || zoom / seconds > MaxZoom))
                    errors.Add($"{path}/changes/{i}: #{e.Id} changes size {N(Math.Exp(zoom))}x in {N(seconds)} s; change the scale smoothly over at least a second");
                from = to;
            }
        }

        foreach (var (ka, kb, clash) in Clashes(elements, target, duration))
        {
            var (a, b) = (elements[ka], elements[kb]);
            errors.Add(b.Text is not null
                    ? $"/elements/{ka}: #{a.Id} \"{a.Text}\" and #{b.Id} \"{b.Text}\" overlap from {N(clash)} s; texts shown together must not overlap: move one box, or let the first text leave before the second enters"
                    : Small(b, target)
                    ? $"/elements/{kb}: #{b.Id} is a small picture and shares space with #{a.Id} \"{a.Text}\" from {N(clash)} s; a logo or an icon and a text do not overlap at any layer: move one of them so they stand apart; if the picture marks this text on purpose (a strike, an underline, a circle), attach it to the text with attachTo"
                    : $"/elements/{kb}: #{b.Id} on layer {b.Layer} covers #{a.Id} \"{a.Text}\" on layer {a.Layer} from {N(clash)} s; move it away from the text or put it on a lower layer");
        }
        return errors;
    }

    static void CheckMove(PlanMove move, PlanBox box, string path, RenderTarget target, List<string> errors)
    {
        var distance = Math.Sqrt(Math.Pow(move.Dx ?? 0, 2) + Math.Pow(move.Dy ?? 0, 2));
        if (distance > 1 && (move.Duration <= 0 || distance / move.Duration / target.Height > MaxSpeed))
            errors.Add($"{path}: moves {N(distance)} px in {N(move.Duration)} s, {(move.Duration <= 0 ? "instantly" : $"{(distance / move.Duration / target.Height).ToString("0.00", CultureInfo.InvariantCulture)} frame heights per second")}; the limit is {MaxSpeed} frame heights per second: come in from closer or over a longer time");
        if (move.Scale is { } scale && scale > 0 && Math.Abs(Math.Log(scale)) > 0.01 && (move.Duration <= 0 || Math.Abs(Math.Log(scale)) / move.Duration > MaxZoom))
            errors.Add($"{path}: scales from {N(scale)}x in {N(move.Duration)} s; change the scale smoothly over at least a second");
    }

    static IEnumerable<(double From, double To, PlanBox Box)> Segments(PlanElement e, double duration)
    {
        foreach (var segment in Shown(e, duration))
        {
            var from = segment.From;
            foreach (var gap in (e.Gaps ?? []).OrderBy(g => g.From))
            {
                if (gap.To <= from || gap.From >= segment.To)
                    continue;
                if (gap.From > from)
                    yield return (from, gap.From, segment.Box);
                from = Math.Max(from, gap.To);
            }
            if (segment.To > from)
                yield return (from, segment.To, segment.Box);
        }
    }

    static IEnumerable<(double From, double To, PlanBox Box)> Shown(PlanElement e, double duration)
    {
        var start = e.Enter.At + VisibleShare * e.Enter.Duration;
        var end = e.Exit is { } exit ? exit.At + (1 - VisibleShare) * exit.Duration : duration;
        var box = e.Box!;
        foreach (var change in (e.Changes ?? []).Where(c => c.Box is not null).OrderBy(c => c.At))
        {
            var moved = change.At + (change.Duration ?? 0);
            if (change.At > start)
                yield return (start, change.At, box);
            if (change.Fade == true)
            {
                box = change.Box!;
                start = Math.Max(start, moved);
                continue;
            }
            if (moved <= change.At)
                yield return (Math.Max(start, change.At), Math.Max(start, moved), Union(box, change.Box!));
            for (var t = change.At; t < moved - 1e-9; t += MoveStep)
            {
                var next = Math.Min(moved, t + MoveStep);
                var (from, to) = (Math.Max(start, t), Math.Max(start, next));
                if (to > from)
                    yield return (from, to, Union(Lerp(box, change.Box!, (t - change.At) / (moved - change.At)), Lerp(box, change.Box!, (next - change.At) / (moved - change.At))));
            }
            box = change.Box!;
            start = Math.Max(start, moved);
        }
        if (end > start)
            yield return (start, end, box);
    }

    static PlanBox Lerp(PlanBox a, PlanBox b, double p) =>
        new(a.X + (b.X - a.X) * p, a.Y + (b.Y - a.Y) * p, a.W + (b.W - a.W) * p, a.H + (b.H - a.H) * p);

    static PlanBox Union(PlanBox a, PlanBox b)
    {
        var (x, y) = (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
        return new(x, y, Math.Max(a.X + a.W, b.X + b.W) - x, Math.Max(a.Y + a.H, b.Y + b.H) - y);
    }

    public static double? Covered(PlanElement text, PlanElement other, double duration, double share) =>
        Segments(text, duration).SelectMany(st => Segments(other, duration)
            .Where(so => Math.Min(st.To, so.To) - Math.Max(st.From, so.From) > 0.05
                && Math.Max(0, Math.Min(st.Box.X + st.Box.W, so.Box.X + so.Box.W) - Math.Max(st.Box.X, so.Box.X)) * Math.Max(0, Math.Min(st.Box.Y + st.Box.H, so.Box.Y + so.Box.H) - Math.Max(st.Box.Y, so.Box.Y)) > share * st.Box.W * st.Box.H)
            .Select(so => Math.Max(st.From, so.From))).Order().Cast<double?>().FirstOrDefault();

    static bool Intersect(PlanBox a, PlanBox b) =>
        Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X) > OverlapTolerance && Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y) > OverlapTolerance;

    static bool Outside(PlanBox box, (double Left, double Top, double Right, double Bottom) safe, bool horizontal) =>
        box.Y < safe.Top - Tolerance || box.Y + box.H > safe.Bottom + Tolerance || horizontal && (box.X < safe.Left - Tolerance || box.X + box.W > safe.Right + Tolerance);

    static double Cx(PlanBox b) => b.X + b.W / 2;

    static double Cy(PlanBox b) => b.Y + b.H / 2;

    static string N(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
}
