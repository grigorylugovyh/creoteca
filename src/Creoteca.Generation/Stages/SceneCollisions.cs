using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public sealed record Collision(string Text, string Other, double From, bool Picture);

public static class SceneCollisions
{
    public const double Visible = 0.3;
    const double Tolerance = 4;

    public static async Task<List<Collision>> FindAsync(PlayerSession session, SceneDirection plan, RenderTarget target)
    {
        var elements = plan.Scenes.SelectMany(s => s.Elements).ToList();
        var ground = elements.Where(e => e.Bleed == true).Select(e => e.Id).ToHashSet();
        var allowed = elements.SelectMany(e => new[] { e.AttachTo, e.On }.OfType<string>().SelectMany(o => new[] { (e.Id, o), (o, e.Id) })).ToHashSet();
        var runs = new Dictionary<(string, string), int>();
        var found = new Dictionary<(string, string), Collision>();
        for (var i = 0; i * CompositionLinter.Step < target.Duration - 1e-9; i++)
        {
            var time = i * CompositionLinter.Step;
            var texts = (await session.InspectAsync(time, touches: true)).Where(t => t.Id is not null && t.Opacity >= Visible).ToList();
            var now = new Dictionary<(string, string), bool>();
            foreach (var text in texts)
                foreach (var other in text.Touches ?? [])
                    if (!ground.Contains(other) && !allowed.Contains((text.Id!, other)))
                        now[(text.Id!, other)] = true;
            for (var a = 0; a < texts.Count; a++)
            for (var b = a + 1; b < texts.Count; b++)
            {
                var (first, second) = string.CompareOrdinal(texts[a].Id, texts[b].Id) < 0 ? (texts[a], texts[b]) : (texts[b], texts[a]);
                if (first.Id == second.Id || allowed.Contains((first.Id!, second.Id!)) || (first.Ancestors ?? []).Contains(second.Id) || (second.Ancestors ?? []).Contains(first.Id) || !Meet(first, second))
                    continue;
                now.TryAdd((first.Id!, second.Id!), false);
            }
            foreach (var (key, picture) in now)
            {
                runs[key] = runs.GetValueOrDefault(key) + 1;
                if (runs[key] == CompositionLinter.SustainedFrames)
                    found.TryAdd(key, new(key.Item1, key.Item2, time - (CompositionLinter.SustainedFrames - 1) * CompositionLinter.Step, picture));
            }
            foreach (var key in runs.Keys.Where(k => !now.ContainsKey(k)).ToList())
                runs[key] = 0;
        }
        return [.. found.Values];
    }

    static bool Meet(FrameText a, FrameText b) =>
        Glyphs(a).Any(x => Glyphs(b).Any(y =>
            Math.Min(x.X + x.Width, y.X + y.Width) - Math.Max(x.X, y.X) > Tolerance
            && Math.Min(x.Y + x.Height, y.Y + y.Height) - Math.Max(x.Y, y.Y) > Tolerance));

    static IEnumerable<Rect> Glyphs(FrameText text) =>
        text.Inks is { Count: > 0 } inks ? inks : [new Rect(text.X, text.Y, text.Width, text.Height)];
}
