using System.Globalization;
using Creoteca.Render.Capture;

namespace Creoteca.Generation.Stages;

public static class TextGuide
{
    public const double HeadlineFont = 72;
    public const int HeadlineWords = 6;
    public const double TextFont = 56;
    public const double ContactFont = 48;
    public const double MinSeconds = 0.8;
    public const double WordsPerSecond = 3;

    public static string Text =>
        $"заголовок (role headline) и фигура от {N(HeadlineFont)} px при ширине 1080 и до {HeadlineWords} слов; остальной текст от {N(TextFont)} px, контакты от {N(ContactFont)} px; одновременно на экране до {Creoteca.Render.Validation.HardRules.MaxTextsOnScreen} надписей и {Creoteca.Render.Validation.HardRules.MaxWordsOnScreen} слов; надпись видна не меньше max({N(MinSeconds)} с, число слов / {N(WordsPerSecond)} в секунду). Одна мысль на шаг, развязка в последние 2–3 с";

    public const double FaintBackground = 0.3;

    public static IEnumerable<string> Backgrounds(SceneDirection plan)
    {
        foreach (var scene in plan.Scenes)
        {
            var visible = scene.Elements.Where(e => e.Bleed == true).Any(e =>
                !System.Text.RegularExpressions.Regex.Matches(scene.Layout, $$"""\[data-slot\s*=\s*["']?{{System.Text.RegularExpressions.Regex.Escape(e.Id)}}["']?\][^{]*\{[^}]*?\bopacity\s*:\s*(\d*\.?\d+)""")
                    .Any(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) < FaintBackground));
            if (!visible)
                yield return $"scene {scene.Id} has no visible background: put a site photo or a textured graphic with bleed behind it, at opacity from {N(FaintBackground)}";
        }
    }

    public static double Goal(PlanElement e, RenderTarget target) =>
        (e.Role == "headline" || e.Font == "figure" ? HeadlineFont : e.Role == "contact" ? ContactFont : TextFont) * target.Width / 1080.0;

    public static IEnumerable<string> Fonts(IEnumerable<PlanElement> placed, RenderTarget target)
    {
        foreach (var e in placed.Where(e => e is { Text: not null, FontSize: > 0 }))
        {
            var guide = Goal(e, target);
            if (e.FontSize < guide - 0.5)
                yield return $"#{e.Id} is {N(e.FontSize!.Value)} px; {(e.Role == "headline" ? "a headline" : e.Font == "figure" ? "a figure" : e.Role == "contact" ? "a contact" : "a text")} reads best from {N(guide)} px, but the layout leaves it no room for more";
        }
    }

    public static IEnumerable<string> Timing(SceneDirection plan)
    {
        foreach (var scene in plan.Scenes)
        {
            var texts = scene.Elements.Where(e => e.Text is not null).ToList();
            foreach (var e in texts)
            {
                var words = QualityRules.Words(e.Text);
                if (e.Role == "headline" && words > HeadlineWords)
                    yield return $"#{e.Id}: the headline has {words} words; it reads best with up to {HeadlineWords}";
                var shown = (e.Exit?.At ?? scene.Duration) - (e.Enter?.At ?? 0);
                var need = Math.Max(MinSeconds, words / WordsPerSecond);
                if (shown < need - 0.05)
                    yield return $"#{e.Id} is on screen {N(shown)} s; {words} words need {N(need)} s to be read";
            }
        }
    }

    static string N(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
}
