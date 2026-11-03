using System.Globalization;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Render.Validation;

public static class CompositionLinter
{
    public const double Step = 0.25;
    public const int SustainedFrames = 3;
    const double VisibleOpacity = 0.95;
    const double Tolerance = 2;
    const double OverlapOpacity = 0.3;
    const double OverlapTolerance = 4;
    const double MinContrast = 3;
    const int ContrastEvery = 2;
    const int ContrastSustained = 2;
    const double MaxFrozenSeconds = 1.5;
    const double PartialOpacity = 0.3;

    public static double MinFontSize(RenderTarget target) => 40.0 * target.Width / 1080;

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
        errors.InsertRange(0, (await session.RuntimeErrorsAsync()).Select(e => new ValidationError("js", e.Code, e.Message)));
        errors.AddRange(session.BlockedRequests.Distinct().Select(url => new ValidationError("html", "composition.network", $"{url} is outside the composition; use only assets from the catalog")));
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
            if (largest < minFont)
                errors.Add(new($"#{id}", "text.small", $"text is {Seconds(largest)} px at most, it must be at least {Seconds(minFont)} px to be read on a phone"));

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

            var seenWhole = false;
            var partial = 0;
            foreach (var (time, text) in samples)
            {
                seenWhole |= text is { Opacity: >= VisibleOpacity, Partial: false };
                partial = seenWhole && text is { Opacity: >= PartialOpacity, Partial: true } ? partial + 1 : 0;
                if (partial != SustainedFrames)
                    continue;
                errors.Add(new($"#{id}", "text.partial", $"from {Seconds(time - (SustainedFrames - 1) * Step)} s only part of \"{text!.Text}\" is left on screen after the whole phrase was shown; let the phrase leave together"));
                break;
            }

            if (samples.FirstOrDefault(s => s.Text is { Opacity: >= VisibleOpacity, Wrapped.Length: > 0 }) is { Text: { } wrapped } at)
                errors.Add(new($"#{id}", "text.wrap", $"at {Seconds(at.Time)} s \"{wrapped.Wrapped![0]}\" is split across lines; keep a number and its currency on one line with &nbsp; or white-space: nowrap, or make the text smaller"));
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
        string? previous = null;
        var frozenSince = 0.0;
        var frozenReported = false;
        for (var i = 0; i < frames.Count; i++)
        {
            var (time, texts) = frames[i];
            await session.SeekAsync(time);
            var signature = await session.EvaluateAsync<string>("() => window.__creoteca.signature()");
            if (signature != previous)
            {
                frozenSince = time;
                frozenReported = false;
            }
            else if (!frozenReported && time - frozenSince >= MaxFrozenSeconds - 1e-6)
            {
                errors.Add(new("timeline", "composition.frozen", $"from {Seconds(frozenSince)} s to {Seconds(time)} s nothing moves; keep the frame alive with a slow drift, a zoom on the photo or a small motion of the motif"));
                frozenReported = true;
            }
            previous = signature;
            if (i % ContrastEvery != 0)
                continue;

            var shown = texts.Where(t => t.Id is not null && t.Opacity >= VisibleOpacity && t.Luminance is not null).ToList();
            var low = new HashSet<string>();
            if (shown.Count > 0)
            {
                var backgrounds = await session.BackgroundLuminanceAsync(await session.CaptureWithoutTextAsync(time), shown);
                for (var k = 0; k < shown.Count; k++)
                {
                    if (backgrounds[k] is not { } background || runs.GetValueOrDefault(shown[k].Id!) < 0)
                        continue;
                    var ratio = Contrast(shown[k].Luminance!.Value, background);
                    if (ratio >= MinContrast)
                        continue;
                    low.Add(shown[k].Id!);
                    var run = runs.GetValueOrDefault(shown[k].Id!) + 1;
                    runs[shown[k].Id!] = run;
                    if (run < ContrastSustained)
                        continue;
                    errors.Add(new($"#{shown[k].Id}", "text.contrast", $"at {Seconds(time)} s text \"{shown[k].Text}\" has contrast {ratio.ToString("0.0", CultureInfo.InvariantCulture)}:1 with what is behind it, it must be at least {Seconds(MinContrast)}:1; change the text color, darken or lighten the background under it, or put the text on a plate"));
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
