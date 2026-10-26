namespace Creoteca.Render.Capture;

public sealed record RenderTarget(string Format, int Width, int Height, int Fps, int Duration)
{
    public int FrameCount => Duration * Fps;
}
