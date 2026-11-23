namespace Creoteca.Render.Capture;

public sealed record PlayerFile(byte[] Bytes, string ContentType);

public static class PlayerFiles
{
    static readonly HashSet<string> Names = ["player.html", "player.css", "player.js", "composition.html", "composition.js", "vendor/gsap/gsap.min.js", "vendor/gsap/SplitText.min.js", "vendor/gsap/MorphSVGPlugin.min.js"];

    static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".webm"] = "video/webm",
        [".woff2"] = "font/woff2",
    };

    public static string LibraryRoot => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    public static PlayerFile? Read(string name)
    {
        if (name == "fonts.js")
            return new PlayerFile(System.Text.Encoding.UTF8.GetBytes(Dictionaries.FontFaces.Script(Dictionaries.Vocabularies.Default.Fonts)), ContentTypeOf(name));
        if (name == "dictionaries.js")
            return new PlayerFile(System.Text.Encoding.UTF8.GetBytes(Dictionaries.Vocabularies.Default.RuntimeScript()), ContentTypeOf(name));
        if (!Names.Contains(name))
            return null;
        using var stream = typeof(PlayerFiles).Assembly.GetManifestResourceStream($"Creoteca.Render.Player.{name}");
        if (stream is null)
            return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new PlayerFile(memory.ToArray(), ContentTypeOf(name));
    }

    public static string? Resolve(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative) || relative.Contains(':'))
            return null;
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var full = Path.GetFullPath(Path.Combine(rootFull, relative));
        return full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
    }

    public static string ContentTypeOf(string path) =>
        ContentTypes.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");
}
