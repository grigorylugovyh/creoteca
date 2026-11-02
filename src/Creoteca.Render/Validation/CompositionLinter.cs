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
                errors.Add(new($"#{id}", "safeZone.violation", $"from {Seconds(start)} s text is at x {Seconds(text!.X)}–{Seconds(text.X + text.Width)}, y {Seconds(text.Y)}–{Seconds(text.Y + text.Height)}; keep it inside x {Seconds(safe.Left)}–{Seconds(safe.Right)}, y {Seconds(safe.Top)}–{Seconds(safe.Bottom)}"));
                break;
            }
        }
        return errors;
    }

    static bool Outside(FrameText text, (double Left, double Top, double Right, double Bottom) safe, bool horizontal) =>
        text.Y < safe.Top - Tolerance || text.Y + text.Height > safe.Bottom + Tolerance
        || horizontal && (text.X < safe.Left - Tolerance || text.X + text.Width > safe.Right + Tolerance);

    static string Seconds(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
}
