using System.Globalization;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;

namespace Creoteca.Render.Validation;

public static class CompositionLinter
{
    public const double Step = 0.25;
    const double SubjectSettle = 0.6;
    const double MotionStep = 0.1;
    const int MotionWindow = 3;
    const double MaxSpeed = 0.5;
    const double MaxZoom = 2;
    const double MinZoomArea = 0.01;
    const double PulseGrowth = 1.25;
    const double PulseSeconds = 1.2;
    const double SubjectLeave = 0.4;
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
    const double MinEasedDuration = 0.2;
    const int MinEases = 3;
    const double MaxEaseShare = 0.5;
    const int MinElements = 5;
    const double MinHeroShare = 0.6;
    const double MinReadSeconds = 1;
    const double WordsPerSecond = 3;
    const int HeroFrames = 6;
    const double MinOfferFont = 140;
    const double MinCtaFont = 48;
    const double MinOfferDetailFont = 44;
    const double LayoutTolerance = 24;
    const int MaxSamePlace = 2;
    const double MinSustainedSeconds = 1;
    const double MaxEmptySeconds = 1;
    const double QueueTolerance = 1;
    const double FinalHoldSeconds = 3.5;
    const double MinKickerFont = 28;
    const double EventTolerance = 0.4;
    const double EventOpacity = 0.5;
    const double ExtraStep = 0.5;
    const double MaxPhotoScale = 1.5;
    const int SmallPhotoSide = 300;
    const double MinShownPhoto = 0.85;
    const int FullFramePhoto = 1080;
    const double FadeFloor = 0.02;
    const double MaxCrossfadeSeconds = 0.3;

    public static double MinFontSize(RenderTarget target) => 40.0 * target.Width / 1080;

    public static async Task<IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)>> SampleAsync(PlayerSession session)
    {
        var frames = new List<(double, IReadOnlyList<FrameText>)>();
        for (var i = 0; i * Step < session.Target.Duration; i++)
            frames.Add((i * Step, await session.InspectAsync(i * Step)));
        return frames;
    }

    public static async Task<List<ValidationError>> LintAsync(PlayerSession session, Composition composition, IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)>? sampled = null, IReadOnlyList<SubjectScale>? subjects = null, IReadOnlyList<PlannedEvent>? events = null, IReadOnlyCollection<string>? cast = null, IReadOnlyDictionary<string, int>? scenes = null)
    {
        var frames = sampled ?? await SampleAsync(session);
        var errors = Lint(session.Target, composition, frames);
        if (scenes is { Count: > 0 })
            errors.AddRange(Crossfades(frames, scenes));
        errors.AddRange(Reading(frames));
        errors.AddRange(await LintPixelsAsync(session, frames));
        errors.AddRange(Shapes(await session.ShapesAsync()));
        errors.AddRange(Motion(await SampleBoxesAsync(session), session.Target));
        if (subjects is not null)
            errors.AddRange(await SubjectsAsync(session, subjects));
        if (events is { Count: > 0 })
        {
            var ids = events.Select(e => e.Id).Distinct().ToList();
            var visibility = new List<(double, IReadOnlyDictionary<string, double>)>();
            for (var i = 0; i * MotionStep < session.Target.Duration - 1e-9; i++)
                visibility.Add((i * MotionStep, await session.VisibilityAsync(ids, i * MotionStep)));
            errors.AddRange(Events(visibility, events));
        }
        var photos = new List<(double, IReadOnlyList<PhotoView>)>();
        for (var i = 0; i * ExtraStep < session.Target.Duration - 1e-9; i++)
            photos.Add((i * ExtraStep, await session.PhotosAsync(i * ExtraStep)));
        errors.AddRange(Photos(photos));
        if (cast is { Count: > 0 })
        {
            var strays = new List<(double, IReadOnlyList<string>)>();
            for (var i = 0; i * ExtraStep < session.Target.Duration - 1e-9; i++)
                strays.Add((i * ExtraStep, await session.StraysAsync(cast, i * ExtraStep)));
            errors.AddRange(Extras(strays));
        }
        errors.InsertRange(0, (await session.RuntimeErrorsAsync()).Select(e => new ValidationError("js", e.Code, e.Message)));
        errors.AddRange(session.BlockedRequests.Distinct().Select(url => new ValidationError("html", "composition.network", $"{url} is outside the composition; use only assets from the catalog")));
        return errors;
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

    static async Task<List<ValidationError>> SubjectsAsync(PlayerSession session, IReadOnlyList<SubjectScale> subjects)
    {
        var errors = new List<ValidationError>();
        var target = session.Target;
        var safeWidth = target.Width * (1 - target.SafeInsets.Left - target.SafeInsets.Right);
        foreach (var subject in subjects)
        {
            var (from, to) = subject.End - subject.Start > SubjectSettle + SubjectLeave ? (subject.Start + SubjectSettle, subject.End - SubjectLeave) : (subject.Start, subject.End);
            var samples = new List<SubjectMark?>();
            for (var time = from; time <= to + 1e-6; time += Step)
                samples.Add((await session.SubjectsAsync(time)).Where(m => m.Step == subject.Step).MaxBy(m => m.Width));
            var seen = samples.OfType<SubjectMark>().ToList();
            if (seen.Count == 0)
            {
                errors.Add(new("timeline", "subject.missing", $"{subject.Step}: no visible element with data-subject=\"{subject.Step}\" from {Seconds(from)} to {Seconds(to)} s; mark the main subject of the step"));
                continue;
            }
            var width = samples.Select(m => m?.Width ?? 0).Order().ElementAt(samples.Count / 2);
            var share = width / safeWidth;
            if (share < subject.MinShare)
                errors.Add(new(seen[0].Target, "subject.small", $"{subject.Step}: the main subject is {share * 100:0}% of the safe zone width, the plan asks for at least {subject.MinShare * 100:0}%; make it larger, let it run past the safe zone if it is a photo or a shape"));
        }
        return errors;
    }

    public static List<ValidationError> Reading(IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> frames)
    {
        var ids = frames.SelectMany(f => f.Texts).Select(t => t.Id).OfType<string>().ToHashSet();
        var runs = new List<(string Id, string Text, double Start, double End, double Y, double X, int Words)>();
        foreach (var id in ids)
        {
            var samples = frames.Select(f => (f.Time, Text: f.Texts.FirstOrDefault(t => t.Id == id))).ToList();
            var first = samples.FindIndex(s => Readable(s.Text) && !(s.Text!.Ancestors ?? []).Any(ids.Contains));
            if (first < 0)
                continue;
            var last = first;
            while (last + 1 < samples.Count && Readable(samples[last + 1].Text))
                last++;
            var text = samples[first].Text!;
            if (last + 1 == samples.Count)
                continue;
            var end = samples[last + 1].Time;
            runs.Add((id, text.Text, samples[first].Time, end, text.Y, text.X, Words(text.Text)));
        }
        var errors = new List<ValidationError>();
        var cursor = 0.0;
        foreach (var run in runs.OrderBy(r => r.Start).ThenBy(r => r.Y).ThenBy(r => r.X))
        {
            var begin = Math.Max(run.Start, cursor);
            var finish = begin + run.Words / WordsPerSecond;
            if (begin > run.Start && finish > run.End + QueueTolerance)
                errors.Add(new($"#{run.Id}", "text.queue", $"from {Seconds(run.Start)} s \"{run.Text}\" appears while the viewer is still reading other texts; read one after another they need until {Seconds(finish)} s, but it leaves at {Seconds(run.End)} s; show one message at a time: let the texts of the previous step leave before it enters, drop extra labels, or hold it longer"));
            cursor = Math.Max(cursor, Math.Min(finish, run.End));
        }
        return errors;
    }

    static bool Readable(FrameText? text) => text is { Opacity: >= VisibleOpacity, Partial: false } && text.Role != "ticker";

    static int Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));

    public static List<ValidationError> Shapes(IReadOnlyList<ShapeChange> shapes)
    {
        var errors = new List<ValidationError>();
        foreach (var shape in shapes.Where(s => s is { Method: "attr", Compatible: false }))
            errors.Add(new(shape.Target, "shape.attr", $"at {Seconds(shape.Start)} s the path outline is tweened through attr.d between shapes with different points, so the in-between frames are crooked; use morphSVG: tl.to(path, {{ morphSVG: newPath, duration }}, start)"));
        foreach (var group in shapes.GroupBy(s => s.Target).Where(g => g.Count() > 1))
            errors.Add(new(group.Key, "shape.repeat", $"the shape changes {group.Count()} times (at {string.Join(", ", group.Select(s => Seconds(s.Start)))} s); an element changes its shape once, then it stays or leaves; for a new meaning bring a new element"));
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

            var (held, longest, words) = (0, 0, 0);
            foreach (var (_, text) in samples)
            {
                var full = text is { Opacity: >= VisibleOpacity, Partial: false } && text.Role != "ticker";
                held = full ? held + 1 : 0;
                longest = Math.Max(longest, held);
                if (full)
                    words = Math.Max(words, text!.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit)));
            }
            var reading = Math.Max(MinReadSeconds, words / WordsPerSecond);
            if (longest > 0 && longest * Step < reading - Step)
                errors.Add(new($"#{id}", "text.short", $"text \"{samples.First(s => s.Text is { Opacity: >= VisibleOpacity }).Text!.Text}\" is fully visible for {Seconds(longest * Step)} s, a viewer needs at least {Seconds(reading)} s to read {words} words; hold it longer or make the step longer"));

            if (samples.FirstOrDefault(s => s.Text is { Opacity: >= VisibleOpacity, Wrapped.Length: > 0 }) is { Text: { } wrapped } at)
                errors.Add(new($"#{id}", "text.wrap", $"at {Seconds(at.Time)} s \"{wrapped.Wrapped![0]}\" is split across lines; keep a number and its currency on one line with &nbsp; or white-space: nowrap, or make the text smaller"));
        }

        var safeWidth = safe.Right - safe.Left;
        var narrow = 0;
        var heroReported = new HashSet<string>();
        foreach (var (time, texts) in frames)
        {
            var widest = texts.Where(t => t.Id is not null && t.Role != "ticker" && t.Opacity >= VisibleOpacity).MaxBy(t => t.Width);
            narrow = widest is not null && widest.Width < safeWidth * MinHeroShare && time < target.Duration - FinalHoldSeconds - 1e-6 ? narrow + 1 : 0;
            if (narrow != HeroFrames || !heroReported.Add(widest!.Id!))
                continue;
            errors.Add(new($"#{widest.Id}", "text.hero", $"from {Seconds(time - (HeroFrames - 1) * Step)} s the main line \"{widest.Text}\" is {Seconds(widest.Width)} px wide, the main line of a step must fill at least {Seconds(MinHeroShare * 100)}% of the safe zone width ({Seconds(safeWidth * MinHeroShare)} of {Seconds(safeWidth)} px); make it larger or wider"));
        }

        var minOffer = MinOfferFont * target.Width / 1080;
        var all = frames.SelectMany(f => f.Texts).ToList();
        foreach (var offer in all.Where(t => t.Role == "offer" && t.Id is not null && t.Text.Any(char.IsDigit)).Select(t => t.Id!).Distinct())
        {
            var largest = all.Where(t => t.Id == offer || (t.Ancestors ?? []).Contains(offer)).Max(t => t.FontSize);
            if (largest < minOffer)
                errors.Add(new($"#{offer}", "offer.small", $"the price is {Seconds(largest)} px at most, the number of the offer must be at least {Seconds(minOffer)} px; make the number the largest text of the video"));
        }
        foreach (var (role, code, minimum, what) in new[] { ("offer", "offer.detail", MinOfferDetailFont, "conditions next to the price"), ("cta", "cta.small", MinCtaFont, "the button text") })
            foreach (var id in all.Where(t => t.Role == role && t.Id is not null).Select(t => t.Id!).Distinct())
            {
                var smallest = all.Where(t => (t.Id == id || (t.Ancestors ?? []).Contains(id)) && t.Opacity >= VisibleOpacity)
                    .SelectMany(t => t.Parts ?? []).Where(p => p.FontSize > 0)
                    .GroupBy(p => p.Text).Select(g => (Text: g.Key, Size: g.Select(p => p.FontSize).Order().ElementAt(g.Count() / 2))).OrderBy(p => p.Size).FirstOrDefault();
                var limit = minimum * target.Width / 1080;
                if (smallest.Text is not null && smallest.Size < limit - 0.5)
                    errors.Add(new($"#{id}", code, $"\"{smallest.Text}\" is {Seconds(smallest.Size)} px; {what} must be at least {Seconds(limit)} px to be read on a phone in the final seconds"));
            }

        double? emptySince = null;
        foreach (var (time, texts) in frames.Append((target.Duration, [new FrameText("end", null, "", 0, 0, 0, 0, 0, 1)])))
        {
            var readable = texts.Any(t => t.Id is not null && t.Role != "ticker" && t.Opacity >= VisibleOpacity && !t.Partial);
            if (!readable)
            {
                emptySince ??= time;
                continue;
            }
            if (emptySince is { } since && time - since > MaxEmptySeconds + 1e-6)
                errors.Add(new("timeline", "frame.empty", $"from {Seconds(since)} to {Seconds(time)} s no text is fully readable; overlap the change of steps so the next text is readable before the previous one leaves, or keep the previous one longer"));
            emptySince = null;
        }

        var lines = frames.SelectMany(f => f.Texts).Where(t => t.Id is not null && t.Role is null or "headline" && t.Opacity >= VisibleOpacity).GroupBy(t => t.Id).Select(g => g.First()).ToList();
        var same = lines.Select(a => lines.Where(b => Math.Abs(a.X - b.X) <= LayoutTolerance && Math.Abs(a.Y - b.Y) <= LayoutTolerance).ToList()).MaxBy(g => g.Count);
        if (same is { Count: > MaxSamePlace })
            errors.Add(new("timeline", "layout.repeat", $"{same.Count} lines ({string.Join(", ", same.Select(t => $"#{t.Id}"))}) all appear at x {Seconds(same[0].X)}, y {Seconds(same[0].Y)}; give neighbouring steps different layouts: change the zone, alignment and scale of the main line"));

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

    public static List<ValidationError> Events(IReadOnlyList<(double Time, IReadOnlyDictionary<string, double> Opacity)> frames, IReadOnlyList<PlannedEvent> plan)
    {
        var errors = new List<ValidationError>();
        foreach (var planned in plan)
        {
            var peak = frames.Max(f => f.Opacity.GetValueOrDefault(planned.Id));
            var track = frames.Select(f => (f.Time, Shown: peak > 0 && f.Opacity.GetValueOrDefault(planned.Id) >= peak * EventOpacity)).ToList();
            bool Near(double time) => Math.Abs(time - planned.At) <= EventTolerance + 1e-6;
            var changes = track.Skip(1).Select((f, i) => (f.Time, Rise: f.Shown && !track[i].Shown, Fall: !f.Shown && track[i].Shown)).ToList();
            var (done, saw) = planned.Kind switch
            {
                "enter" => (changes.Any(c => c.Rise && Near(c.Time)) || track.Count > 0 && track[0].Shown && Near(0), "appears"),
                "exit" => (changes.Any(c => c.Fall && Near(c.Time)), "leaves"),
                _ => (track.Any(f => f.Shown && Near(f.Time)), "is visible"),
            };
            if (done)
                continue;
            var actual = planned.Kind switch
            {
                "enter" => changes.FirstOrDefault(c => c.Rise) is { Rise: true } r ? $"it appears at {Seconds(r.Time)} s" : track.Any(f => f.Shown) ? "it is already on screen" : "it never appears",
                "exit" => changes.FirstOrDefault(c => c.Fall) is { Fall: true } f ? $"it leaves at {Seconds(f.Time)} s" : "it never leaves",
                _ => track.Any(f => f.Shown) ? "it is not visible then" : "it never appears",
            };
            errors.Add(new($"#{planned.Id}", "plan.event", $"the plan says #{planned.Id} {saw} at {Seconds(planned.At)} s, but {actual}; follow the timing of the plan within {Seconds(EventTolerance)} s and keep data-id=\"{planned.Id}\" on that element"));
        }
        return errors;
    }

    public static List<ValidationError> Photos(IReadOnlyList<(double Time, IReadOnlyList<PhotoView> Views)> frames)
    {
        var errors = new List<ValidationError>();
        var runs = new Dictionary<(string, string), int>();
        foreach (var (time, views) in frames)
        {
            var seen = new HashSet<(string, string)>();
            foreach (var view in views)
            {
                var small = Math.Min(view.NaturalWidth, view.NaturalHeight) < SmallPhotoSide;
                foreach (var (code, bad) in new[] { ("image.upscaled", view.NaturalWidth < FullFramePhoto && view.Scale > MaxPhotoScale + 0.05), ("image.cropped", small && view.Shown < MinShownPhoto) })
                {
                    if (!bad || !seen.Add((view.Target, code)))
                        continue;
                    runs[(view.Target, code)] = runs.GetValueOrDefault((view.Target, code)) + 1;
                    if (runs[(view.Target, code)] != SustainedFrames)
                        continue;
                    errors.Add(new(view.Target, code, code == "image.upscaled"
                        ? $"at {Seconds(time)} s the {view.NaturalWidth}×{view.NaturalHeight} photo is shown {view.Scale:0.0}× its own size and looks blurry; show it at most {MaxPhotoScale}× ({Math.Floor(view.NaturalWidth * MaxPhotoScale)} px wide), or draw the object instead"
                        : $"at {Seconds(time)} s only {view.Shown * 100:0}% of the small {view.NaturalWidth}×{view.NaturalHeight} photo is visible; show a small photo whole (object-fit: contain, no tight frame), never cut a fragment out of it"));
                }
            }
            foreach (var key in runs.Keys.Where(k => !seen.Contains(k)).ToList())
                runs[key] = 0;
        }
        return errors;
    }

    public static List<ValidationError> Crossfades(IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> frames, IReadOnlyDictionary<string, int> scenes)
    {
        var errors = new List<ValidationError>();
        var runs = new Dictionary<(string, string), double>();
        var reported = new HashSet<(int, int)>();
        for (var i = 0; i < frames.Count; i++)
        {
            var partial = frames[i].Texts.Where(t => t.Id is not null && scenes.ContainsKey(t.Id) && t.Opacity > FadeFloor && (t.Opacity < VisibleOpacity || t.Partial)).Select(t => t.Id!).Distinct().ToList();
            var pairs = partial.SelectMany(a => partial.Where(b => scenes[a] < scenes[b]).Select(b => (a, b))).ToHashSet();
            foreach (var key in runs.Keys.Where(k => !pairs.Contains(k)).ToList())
                runs.Remove(key);
            foreach (var (a, b) in pairs)
            {
                runs[(a, b)] = runs.GetValueOrDefault((a, b), frames[i].Time);
                var lasted = frames[i].Time - runs[(a, b)] + (i + 1 < frames.Count ? frames[i + 1].Time - frames[i].Time : 0);
                if (lasted > MaxCrossfadeSeconds + 1e-6 && reported.Add((scenes[a], scenes[b])))
                    errors.Add(new($"#{b}", "scene.crossfade", $"from {Seconds(runs[(a, b)])} s #{a} of the previous scene is still dissolving while #{b} of the next one appears, both half-transparent for more than {Seconds(MaxCrossfadeSeconds)} s; let the previous text leave first, then bring the next one"));
            }
        }
        return errors;
    }

    public static List<ValidationError> Extras(IReadOnlyList<(double Time, IReadOnlyList<string> Strays)> frames)
    {
        var errors = new List<ValidationError>();
        var reported = new HashSet<string>();
        for (var i = 1; i < frames.Count; i++)
            foreach (var stray in frames[i].Strays.Where(frames[i - 1].Strays.Contains).Where(reported.Add))
                errors.Add(new(stray, "plan.extra", $"from {Seconds(frames[i - 1].Time)} s {stray} is on screen, but the plan has no such element; every element must carry a meaning from the plan: remove it, or put it inside a planned element with its data-id"));
        return errors;
    }

    public static List<ValidationError> Frozen(IReadOnlyList<(double Time, string Signature)> frames, double duration)
    {
        var errors = new List<ValidationError>();
        var since = 0.0;
        for (var i = 1; i < frames.Count; i++)
        {
            if (frames[i].Signature != frames[i - 1].Signature)
            {
                since = frames[i].Time;
                continue;
            }
            if (since >= duration - FinalHoldSeconds - 1e-6 || frames[i].Time - since < MaxFrozenSeconds - 1e-6)
                continue;
            errors.Add(new("timeline", "composition.frozen", $"from {Seconds(since)} s to {Seconds(frames[i].Time)} s nothing moves; keep the frame alive with a slow drift, a zoom on the photo or a small motion of the motif; only the final card in the last {Seconds(FinalHoldSeconds)} s may stand still"));
            while (i + 1 < frames.Count && frames[i + 1].Signature == frames[i].Signature)
                i++;
        }
        return errors;
    }

    static async Task<List<ValidationError>> LintPixelsAsync(PlayerSession session, IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> frames)
    {
        var errors = new List<ValidationError>();
        var runs = new Dictionary<string, int>();
        var signatures = new List<(double Time, string Signature)>();
        for (var i = 0; i < frames.Count; i++)
        {
            var (time, texts) = frames[i];
            await session.SeekAsync(time);
            var signature = await session.EvaluateAsync<string>("() => window.__creoteca.signature()");
            signatures.Add((time, signature));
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
        errors.InsertRange(0, Frozen(signatures, session.Target.Duration));
        return errors;
    }

    public static List<ValidationError> Notes(MotionReport motion)
    {
        var notes = new List<ValidationError>();
        var eases = motion.Tweens.Where(t => t.Duration >= MinEasedDuration && t.Ease != "none").GroupBy(t => t.Ease).OrderByDescending(g => g.Count()).ToList();
        var eased = eases.Sum(g => g.Count());
        if (eased >= 3 && (eases.Count < MinEases || eases[0].Count() > eased * MaxEaseShare))
            notes.Add(new("timeline", "motion.eases", $"{eases[0].Count()} of {eased} tweens use {eases[0].Key} and there are {eases.Count} distinct eases; use at least {MinEases} eases that match the meaning: expo.out or power4.out for confident entrances, back.out for springy accents, power3.in for exits, sine.inOut for drift"));

        var sparse = Sustained(motion.Density.Select(s => (s.Time, s.Elements < MinElements)).ToList());
        if (sparse is { } empty)
            notes.Add(new("timeline", "motion.sparse", $"from {Seconds(empty.Start)} s to {Seconds(empty.End)} s the frame has fewer than {MinElements} visible elements; add a background texture, a structural line, a label or an accent shape so the frame does not look empty"));

        return notes;
    }

    static (double Start, double End)? Sustained(List<(double Time, bool Flag)> samples)
    {
        (double Start, double End)? longest = null;
        double? start = null;
        for (var i = 0; i <= samples.Count; i++)
        {
            if (i < samples.Count && samples[i].Flag)
            {
                start ??= samples[i].Time;
                continue;
            }
            if (start is { } s && samples[i - 1].Time + Step - s >= MinSustainedSeconds - 1e-6 && (longest is null || samples[i - 1].Time - s > longest.Value.End - longest.Value.Start))
                longest = (s, samples[i - 1].Time + Step);
            start = null;
        }
        return longest;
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
