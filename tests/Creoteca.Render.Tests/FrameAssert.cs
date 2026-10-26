using SkiaSharp;

namespace Creoteca.Render.Tests;

static class FrameAssert
{
    const int ChannelTolerance = 16;
    const double MaxDifferentPixels = 0.002;

    public static void MatchesReference(byte[] actualPng, string referenceName)
    {
        var referencePath = Repo.Path(Path.Combine("tests", "Creoteca.Render.Tests", "References", referenceName));
        if (Environment.GetEnvironmentVariable("UPDATE_REFERENCES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(referencePath)!);
            File.WriteAllBytes(referencePath, actualPng);
            return;
        }

        Assert.True(File.Exists(referencePath), $"Reference {referencePath} is missing. Run tests with UPDATE_REFERENCES=1 and review the image.");
        var ratio = DifferentPixelRatio(File.ReadAllBytes(referencePath), actualPng);
        if (ratio > MaxDifferentPixels)
        {
            var actualPath = Path.ChangeExtension(referencePath, ".actual.png");
            File.WriteAllBytes(actualPath, actualPng);
            Assert.Fail($"{ratio:P3} of pixels differ from {referenceName}, limit is {MaxDifferentPixels:P3}. Actual frame: {actualPath}");
        }
    }

    public static double DifferentPixelRatio(byte[] expectedPng, byte[] actualPng)
    {
        using var expected = SKBitmap.Decode(expectedPng);
        using var actual = SKBitmap.Decode(actualPng);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);

        var different = 0;
        for (var y = 0; y < expected.Height; y++)
        for (var x = 0; x < expected.Width; x++)
        {
            var e = expected.GetPixel(x, y);
            var a = actual.GetPixel(x, y);
            if (Math.Abs(e.Red - a.Red) > ChannelTolerance
                || Math.Abs(e.Green - a.Green) > ChannelTolerance
                || Math.Abs(e.Blue - a.Blue) > ChannelTolerance)
                different++;
        }
        return (double)different / (expected.Width * expected.Height);
    }
}
