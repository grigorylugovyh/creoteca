using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class QualityRulesTests
{
    [Theory]
    [InlineData("Хочешь Гето на груди?", 1.9)]
    [InlineData("Гарантия 30 дней", 1.5)]
    [InlineData("3590 ₽", 1.0)]
    public void BeatTimeRoundsUpToTenthSoShownMinimumIsEnough(string text, double seconds) =>
        Assert.Equal(seconds, QualityRules.BeatSeconds(text));

    [Theory]
    [InlineData("Гарантия 30 дней", 1.0)]
    [InlineData("ANBU WEAR. Доставка по России и миру. Купить футболку", 3.0)]
    [InlineData("", 0)]
    public void ReadingTimeIsThreeWordsPerSecond(string text, double seconds)
    {
        Assert.Equal(seconds, QualityRules.ReadingSeconds(text), 2);
    }

    [Theory]
    [InlineData(2.3, "один два три четыре пять шесть семь", false)]
    [InlineData(2.0, "один два три четыре пять шесть семь", true)]
    [InlineData(1.0, "коротко", true)]
    [InlineData(1.5, "коротко", false)]
    public void TooShortAllowsRoundedDurations(double seconds, string text, bool tooShort)
    {
        Assert.Equal(tooShort, QualityRules.TooShort(seconds, text, QualityRules.MinSceneSeconds));
    }

    [Theory]
    [InlineData("#FFFFFF", "#000000", 21.0)]
    [InlineData("#FFFFFF", "#FFFFFF", 1.0)]
    [InlineData("#0F2A1F", "#F4F7F2", 14.17)]
    [InlineData("#FFFFFF", "#EEEEEE", 1.16)]
    public void ContrastRatioFollowsWcag(string a, string b, double expected)
    {
        Assert.Equal(expected, QualityRules.Contrast(a, b), 1);
    }

    [Theory]
    [InlineData(1200, 537, false)]
    [InlineData(1600, 1200, true)]
    [InlineData(1080, 1920, true)]
    [InlineData(500, 1200, false)]
    public void FullFrameImageNeedsModerateAspect(int width, int height, bool ok)
    {
        Assert.Equal(ok, QualityRules.FitsFullFrame(width, height));
    }
}
