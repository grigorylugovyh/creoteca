namespace Creoteca.Render.Encoding;

public static class FfmpegTools
{
    public static string Ffmpeg => Locate("ffmpeg");

    public static string Ffprobe => Locate("ffprobe");

    static string Locate(string tool)
    {
        var dir = Environment.GetEnvironmentVariable("CREOTECA_FFMPEG_DIR");
        return string.IsNullOrEmpty(dir) ? tool : Path.Combine(dir, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
    }
}
