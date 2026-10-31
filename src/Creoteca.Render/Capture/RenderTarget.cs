using Creoteca.Render.Platforms;

namespace Creoteca.Render.Capture;

public sealed record RenderTarget(
    string Platform,
    string Format,
    int Width,
    int Height,
    int Fps,
    int Duration,
    int VideoBitrateKbps,
    int AudioBitrateKbps,
    int AudioSampleRateHz,
    Insets SafeInsets)
{
    public int FrameCount => Duration * Fps;

    public string FileName => $"{Platform}-{Format}-{Duration}s.mp4";
}
