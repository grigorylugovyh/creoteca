using System.Globalization;

namespace Creoteca.Generation.Stages;

public static class QualityRules
{
    public const double WordsPerSecond = Creoteca.Render.Validation.HardRules.WordsPerSecond;
    public const double MinSceneSeconds = 1.5;
    public const double TransitionSeconds = 0.5;
    public const double MinBeatSeconds = 1;
    public const double MinTextContrast = 4.5;
    public const double MinAccentContrast = 3;
    public const double MinFullFrameAspect = 0.5;

    public static int Words(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));

    public const double Tolerance = 0.1;

    public static double ReadingSeconds(string? text) => Words(text) / WordsPerSecond;

    public static double BeatSeconds(string? text) => BeatSeconds(Words(text));

    public static double BeatSeconds(int words) => Math.Ceiling(Math.Round(Math.Max(MinBeatSeconds, words / WordsPerSecond + TransitionSeconds) * 10, 6)) / 10;

    public static double NeededSeconds(string? text, double minimum) => Math.Max(minimum, ReadingSeconds(text));

    public static bool TooShort(double seconds, string? text, double minimum) => seconds < NeededSeconds(text, minimum) - Tolerance;

    public static string Seconds(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    public static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public static bool FitsFullFrame(int width, int height) =>
        width > 0 && height > 0 && (double)Math.Min(width, height) / Math.Max(width, height) >= MinFullFrameAspect;

    public static double Luminance(string hex)
    {
        double Channel(int offset)
        {
            var c = int.Parse(hex.AsSpan(offset, 2), NumberStyles.HexNumber) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }
}
