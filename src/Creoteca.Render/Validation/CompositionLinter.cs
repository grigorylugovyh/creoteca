using System.Globalization;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Render.Validation;

public static class CompositionLinter
{
    public const double Step = 0.25;
    const double MotionStep = 0.1;
    const double HistoryStep = 1;
    const int HistoryTolerance = 16;
    const int HistoryPixels = 100;
    const int MotionWindow = 3;
    const double MaxSpeed = HardRules.MaxSpeed;
    const double MaxZoom = HardRules.MaxZoom;
    const double MinZoomArea = 0.01;
    const double PulseGrowth = HardRules.PulseGrowth;
    const double PulseSeconds = HardRules.PulseSeconds;
    public const int SustainedFrames = 3;
    const double VisibleOpacity = 0.95;
    const double Tolerance = 2;
    const double OverlapOpacity = 0.3;
    const double OverlapTolerance = 4;
    const double MinContrast = HardRules.MinContrast;
    const int ContrastEvery = 2;
    const int ContrastSustained = 2;
    const double MinOfferDetailFont = HardRules.MinOfferFont;
    const double MinKickerFont = HardRules.MinKickerFont;

    public static double MinFontSize(RenderTarget target) => HardRules.Px(HardRules.MinFont, target);

    public static async Task<IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)>> SampleAsync(PlayerSession session)
    {
        var frames = new List<(double, IReadOnlyList<FrameText>)>();
        for (var i = 0; i * Step < session.Target.Duration; i++)
            frames.Add((i * Step, await session.InspectAsync(i * Step)));
        return frames;
    }

    public static async Task<List<ValidationError>> LintAsync(PlayerSession session, Composition composition, IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)>? sampled = null)
    {
        var frames = sampled ?? await SampleAsync(session);
        var errors = Lint(session.Target, composition, frames);
        errors.AddRange(await LintPixelsAsync(session, frames));
        errors.AddRange(Shapes(await session.ShapesAsync()));
        errors.AddRange(Motion(await SampleBoxesAsync(session), session.Target));
        errors.InsertRange(0, (await session.RuntimeErrorsAsync()).Select(e => new ValidationError("js", e.Code, e.Message)));
        errors.AddRange(session.BlockedRequests.Distinct().Select(url => new ValidationError("html", "composition.network", $"{url} is outside the composition; use only assets from the catalog")));
        errors.AddRange(await HistoryAsync(session));
        return errors;
    }

    public static async Task<List<ValidationError>> HistoryAsync(PlayerSession session)
    {
        var last = session.Target.Duration - 1.0 / session.Target.Fps;
        var times = Enumerable.Range(0, (int)Math.Ceiling(last / HistoryStep) + 1).Select(i => Math.Min(i * HistoryStep, last)).Distinct().ToList();
        var forward = new Dictionary<double, byte[]>();
        foreach (var time in times)
            forward[time] = await session.CaptureAsync(time);
        var differs = new List<double>();
        foreach (var time in times)
            if (await session.DifferentPixelsAsync(forward[time], await session.CaptureAsync(time), HistoryTolerance) > HistoryPixels)
                differs.Add(time);
        foreach (var time in differs.ToList())
        {
            await session.CaptureAsync(Math.Max(0, time - HistoryStep));
            if (await session.DifferentPixelsAsync(forward[time], await session.CaptureAsync(time), HistoryTolerance) <= HistoryPixels)
                differs.Remove(time);
        }
        return differs.Count == 0
            ? []
            : [new("js", "composition.history", $"the frame at {string.Join(", ", differs.Order().Select(Seconds))} s differs depending on which frames were shown before it; the frame must depend only on the time: compute every state from tl time, performance.now() or Date.now() instead of accumulating it from frame to frame")];
    }

    static async Task<List<IReadOnlyList<ElementBox>>> SampleBoxesAsync(PlayerSession session)
    {
        var frames = new List<IReadOnlyList<ElementBox>>();
        for (var i = 0; i * MotionStep < session.Target.Duration - 1e-9; i++)
            frames.Add(await session.BoxesAsync(i * MotionStep));
        return frames;
    }

    public static List<ValidationError> Motion(IReadOnlyList<IReadOnlyList<ElementBox>> frames, RenderTarget target)
    {
        var errors = new List<ValidationError>();
        var frameArea = (double)target.Width * target.Height;
        var reported = new HashSet<(string, string)>();
        var byKey = frames.Select(f => f.ToDictionary(b => b.Key)).ToList();
        for (var i = 0; i + MotionWindow < byKey.Count; i++)
            foreach (var (key, a) in byKey[i])
            {
                if (!byKey[i + MotionWindow].TryGetValue(key, out var b) || Math.Max(a.Opacity, b.Opacity) < 0.3)
                    continue;
                var seconds = MotionWindow * MotionStep;
                var speed = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) / seconds / target.Height;
                if (speed > MaxSpeed && reported.Add((a.Target, "motion.fast")))
                    errors.Add(new(a.Target, "motion.fast", $"at {Seconds(i * MotionStep)} s it moves at {speed:0.00} frame heights per second, the limit is {MaxSpeed}; ad platforms reject fast flying elements: move slower over a longer time, or fade it out in place instead of flying it off"));
                var (areaA, areaB) = (a.Width * a.Height, b.Width * b.Height);
                if (Math.Min(areaA, areaB) < MinZoomArea * frameArea)
                    continue;
                var zoom = Math.Abs(Math.Log(areaB / areaA)) / 2 / seconds;
                if (zoom > MaxZoom && reported.Add((a.Target, "motion.zoom")))
                    errors.Add(new(a.Target, "motion.zoom", $"at {Seconds(i * MotionStep)} s its size changes {Math.Exp(zoom * seconds):0.0}x in {Seconds(seconds)} s; ad platforms reject flashing zooms: change the scale smoothly over at least a second"));
            }
        foreach (var key in byKey.SelectMany(f => f.Keys).Distinct())
        {
            var track = byKey.Select((f, i) => (Time: i * MotionStep, Box: f.GetValueOrDefault(key))).Where(t => t.Box is { Opacity: >= 0.3 }).ToList();
            for (var i = 0; i < track.Count && !reported.Contains((track[i].Box!.Target, "motion.pulse")); i++)
            {
                var start = track[i].Box!.Width * track[i].Box!.Height;
                var peak = track.Skip(i).TakeWhile(t => t.Time - track[i].Time <= PulseSeconds).ToList();
                var top = peak.MaxBy(t => t.Box!.Width * t.Box!.Height);
                var topArea = top.Box!.Width * top.Box!.Height;
                if (start <= 0 || topArea / start < PulseGrowth * PulseGrowth)
                    continue;
                var back = peak.SkipWhile(t => t.Time <= top.Time).Any(t => t.Box!.Width * t.Box!.Height * PulseGrowth * PulseGrowth <= topArea);
                if (back && reported.Add((track[i].Box!.Target, "motion.pulse")))
                    errors.Add(new(track[i].Box!.Target, "motion.pulse", $"at {Seconds(track[i].Time)} s it grows {Math.Sqrt(topArea / start):0.0}x and shrinks back within {Seconds(PulseSeconds)} s; ad platforms reject pulsing elements: change the scale once, smoothly, and keep it"));
            }
        }
        return errors;
    }

    public static List<ValidationError> Shapes(IReadOnlyList<ShapeChange> shapes)
    {
        var errors = new List<ValidationError>();
        foreach (var shape in shapes.Where(s => s is { Method: "attr", Compatible: false }))
            errors.Add(new(shape.Target, "shape.attr", $"at {Seconds(shape.Start)} s the path outline is tweened through attr.d between shapes with different points, so the in-between frames are crooked; use morphSVG: tl.to(path, {{ morphSVG: newPath, duration }}, start)"));
        return errors;
    }

    static List<ValidationError> Lint(RenderTarget target, Composition composition, IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> frames)
    {
        var errors = new List<ValidationError>();
        if (composition.Format != target.Format || composition.Duration != target.Duration)
            errors.Add(new("composition", "composition.format", $"composition is {composition.Format} {composition.Duration} s, target is {target.Format} {target.Duration} s"));

        foreach (var text in frames.SelectMany(f => f.Texts).Where(t => t.Id is null).Select(t => t.Text).Distinct())
            errors.Add(new("html", "text.id", $"text \"{text}\" has no data-id; put it inside an element with data-id"));

        var safe = (Left: target.Width * target.SafeInsets.Left, Top: target.Height * target.SafeInsets.Top, Right: target.Width * (1 - target.SafeInsets.Right), Bottom: target.Height * (1 - target.SafeInsets.Bottom));
        var minFont = MinFontSize(target);
        foreach (var id in frames.SelectMany(f => f.Texts).Select(t => t.Id).OfType<string>().Distinct())
        {
            var samples = frames.Select(f => (f.Time, Text: f.Texts.FirstOrDefault(t => t.Id == id))).ToList();
            var largest = samples.Max(s => s.Text?.FontSize ?? 0);
            var kicker = samples.FirstOrDefault(s => s.Text is not null).Text is { Role: "kicker" } label && !label.Text.Any(char.IsDigit);
            var limit = kicker ? MinKickerFont * target.Width / 1080 : minFont;
            if (largest < limit)
                errors.Add(new($"#{id}", "text.small", $"text is {Seconds(largest)} px at most, it must be at least {Seconds(limit)} px to be read on a phone{(kicker ? "" : "; only a kicker (data-role=\"kicker\") without numbers may be as small as " + Seconds(MinKickerFont * target.Width / 1080) + " px")}"));

            var run = 0;
            foreach (var (time, text) in samples)
            {
                var outside = text is { Opacity: >= VisibleOpacity } && Outside(text, safe, horizontal: text.Role != "ticker");
                run = outside ? run + 1 : 0;
                if (run != SustainedFrames)
                    continue;
                var start = time - (SustainedFrames - 1) * Step;
                errors.Add(new($"#{id}", "safeZone.violation", $"from {Seconds(start)} s text is at x {Seconds(text!.X)}–{Seconds(text.X + text.Width)}, y {Seconds(text.Y)}–{Seconds(text.Y + text.Height)}; keep it inside x {Seconds(safe.Left)}–{Seconds(safe.Right)}, y {Seconds(safe.Top)}–{Seconds(safe.Bottom)}{(text.Position == "static" ? $"; #{id} has position: static, so its left and top are ignored: set position: absolute on it or on its wrapper" : "")}"));
                break;
            }

            var covered = 0;
            foreach (var (time, text) in samples)
            {
                covered = text is { Opacity: >= VisibleOpacity, CoveredBy: not null } ? covered + 1 : 0;
                if (covered != SustainedFrames)
                    continue;
                errors.Add(new($"#{id}", "text.covered", $"from {Seconds(time - (SustainedFrames - 1) * Step)} s text \"{text!.Text}\" is covered by {text.CoveredBy}; move the graphic away from the text or put it behind the text"));
                break;
            }

            var clipped = 0;
            FrameText? before = null;
            foreach (var (time, text) in samples)
            {
                var still = before is not null && text is not null && Math.Abs(before.X - text.X) < 1 && Math.Abs(before.Y - text.Y) < 1 && Math.Abs(before.Width - text.Width) < 1 && Math.Abs(before.Height - text.Height) < 1;
                before = text;
                clipped = text is { Opacity: >= VisibleOpacity, Clipped: true } && text.Role != "ticker" && still ? clipped + 1 : 0;
                if (clipped != SustainedFrames)
                    continue;
                errors.Add(new($"#{id}", "text.clipped", $"from {Seconds(time - (SustainedFrames - 1) * Step)} s text \"{text!.Text}\" is cut off by the edge of its box or container; make the box larger, the text smaller, or remove overflow: hidden"));
                break;
            }

            if (samples.FirstOrDefault(s => s.Text is { Opacity: >= VisibleOpacity, Wrapped.Length: > 0 }) is { Text: { } wrapped } at)
                errors.Add(new($"#{id}", "text.wrap", $"at {Seconds(at.Time)} s \"{wrapped.Wrapped![0]}\" is split across lines; keep a number and its currency on one line with &nbsp; or white-space: nowrap, or make the text smaller"));
        }

        var all = frames.SelectMany(f => f.Texts).ToList();
        foreach (var id in all.Where(t => t.Role == "offer" && t.Id is not null).Select(t => t.Id!).Distinct())
        {
            var smallest = all.Where(t => (t.Id == id || (t.Ancestors ?? []).Contains(id)) && t.Opacity >= VisibleOpacity)
                .SelectMany(t => t.Parts ?? []).Where(p => p.FontSize > 0)
                .GroupBy(p => p.Text).Select(g => (Text: g.Key, Size: g.Select(p => p.FontSize).Order().ElementAt(g.Count() / 2))).OrderBy(p => p.Size).FirstOrDefault();
            var limit = MinOfferDetailFont * target.Width / 1080;
            if (smallest.Text is not null && smallest.Size < limit - 0.5)
                errors.Add(new($"#{id}", "offer.detail", $"\"{smallest.Text}\" is {Seconds(smallest.Size)} px; conditions next to the price must be at least {Seconds(limit)} px to be read on a phone"));
        }

        var overlaps = new HashSet<(string, string)>();
        foreach (var (time, texts) in frames)
        {
            var shown = texts.Where(t => t.Id is not null && t.Opacity >= OverlapOpacity).ToList();
            for (var i = 0; i < shown.Count; i++)
            for (var j = i + 1; j < shown.Count; j++)
            {
                var (a, b) = string.CompareOrdinal(shown[i].Id, shown[j].Id) < 0 ? (shown[i], shown[j]) : (shown[j], shown[i]);
                if (Related(a, b) || !Intersect(a, b) || !overlaps.Add((a.Id!, b.Id!)))
                    continue;
                errors.Add(new($"#{a.Id}", "text.overlap", $"at {Seconds(time)} s text \"{a.Text}\" overlaps #{b.Id} \"{b.Text}\"; move one of them or let the first one leave before the second one enters"));
            }
        }
        return errors;
    }

    static async Task<List<ValidationError>> LintPixelsAsync(PlayerSession session, IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> frames)
    {
        var errors = new List<ValidationError>();
        var runs = new Dictionary<string, int>();
        for (var i = 0; i < frames.Count; i++)
        {
            var (time, texts) = frames[i];
            if (i % ContrastEvery != 0)
                continue;

            var shown = texts.Where(t => t.Id is not null && t.Opacity >= VisibleOpacity && t.Luminance is not null).ToList();
            var low = new HashSet<string>();
            if (shown.Count > 0)
            {
                var parts = shown.Select(t => t.Parts is { Count: > 0 } p ? p : [new TextPart(t.Text, t.X, t.Y, t.Width, t.Height, t.Luminance)]).ToList();
                var backgrounds = await session.BackgroundLuminanceAsync(await session.CaptureWithoutTextAsync(time), [.. parts.SelectMany(p => p)]);
                var offset = 0;
                for (var k = 0; k < shown.Count; k++)
                {
                    var measured = parts[k].Select((p, j) => (Part: p, Background: backgrounds[offset + j])).ToList();
                    offset += parts[k].Count;
                    var worst = measured.Where(m => m.Background is not null && m.Part.Luminance is not null)
                        .Select(m => (m.Part, Ratio: Contrast(m.Part.Luminance!.Value, m.Background!.Value)))
                        .OrderBy(m => m.Ratio).FirstOrDefault();
                    if (worst.Part is null || runs.GetValueOrDefault(shown[k].Id!) < 0)
                        continue;
                    var ratio = worst.Ratio;
                    if (ratio >= MinContrast)
                        continue;
                    low.Add(shown[k].Id!);
                    var run = runs.GetValueOrDefault(shown[k].Id!) + 1;
                    runs[shown[k].Id!] = run;
                    if (run < ContrastSustained)
                        continue;
                    errors.Add(new($"#{shown[k].Id}", "text.contrast", $"at {Seconds(time)} s text \"{worst.Part.Text}\" has contrast {ratio.ToString("0.0", CultureInfo.InvariantCulture)}:1 with what is behind it, it must be at least {Seconds(MinContrast)}:1; change the text color, darken or lighten the background under it, or put the text on a plate"));
                    runs[shown[k].Id!] = -1;
                }
            }
            foreach (var id in runs.Where(r => r.Value > 0 && !low.Contains(r.Key)).Select(r => r.Key).ToList())
                runs[id] = 0;
        }
        return errors;
    }

    static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    static bool Related(FrameText a, FrameText b) =>
        (a.Ancestors ?? []).Contains(b.Id) || (b.Ancestors ?? []).Contains(a.Id);

    static bool Intersect(FrameText a, FrameText b) =>
        Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X) > OverlapTolerance
        && Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y) > OverlapTolerance;

    static bool Outside(FrameText text, (double Left, double Top, double Right, double Bottom) safe, bool horizontal) =>
        text.Y < safe.Top - Tolerance || text.Y + text.Height > safe.Bottom + Tolerance
        || horizontal && (text.X < safe.Left - Tolerance || text.X + text.Width > safe.Right + Tolerance);

    static string Seconds(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
}
