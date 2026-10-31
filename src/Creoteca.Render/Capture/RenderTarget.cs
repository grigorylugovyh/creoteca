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
    int AudioSampleRateHz)
{
    public int FrameCount => Duration * Fps;

    public string FileName => $"{Platform}-{Format}-{Duration}s.mp4";
}
