using System.Globalization;
using Creoteca.Render.Capture;

namespace Creoteca.Generation.Stages;

public static class TextGuide
{
    public const double HeadlineFont = 64;
    public const int HeadlineWords = 6;
    public const double TextFont = 44;
    public const int WordsOnScreen = 12;
    public const double MinSeconds = 0.8;
    public const double WordsPerSecond = 3;
    const double Step = 0.25;

    public static string Text =>
        $"заголовок (role headline) от {N(HeadlineFont)} px при ширине 1080 и до {HeadlineWords} слов; остальной текст от {N(TextFont)} px; одновременно на экране до {WordsOnScreen} слов; надпись видна не меньше max({N(MinSeconds)} с, число слов / {N(WordsPerSecond)} в секунду). Одна мысль на шаг, развязка в последние 2–3 с";

    public static IEnumerable<string> Fonts(IEnumerable<PlanElement> placed, RenderTarget target)
    {
        var scale = target.Width / 1080.0;
        foreach (var e in placed.Where(e => e is { Text: not null, FontSize: > 0 }))
        {
            var headline = e.Role == "headline";
            var guide = (headline ? HeadlineFont : TextFont) * scale;
            if (e.FontSize < guide - 0.5)
                yield return $"#{e.Id} is {N(e.FontSize!.Value)} px; a {(headline ? "headline" : "text")} reads best from {N(guide)} px";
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
            for (var t = 0.0; t < scene.Duration; t += Step)
            {
                var at = t;
                var words = texts.Where(e => (e.Enter?.At ?? 0) <= at && at < (e.Exit?.At ?? scene.Duration)).Sum(e => QualityRules.Words(e.Text));
                if (words > WordsOnScreen)
                {
                    yield return $"scene {scene.Id} at {N(at)} s shows {words} words at once; keep it to {WordsOnScreen}";
                    break;
                }
            }
        }
    }

    static string N(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
}
