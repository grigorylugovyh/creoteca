namespace Creoteca.Render.Model;

public sealed class IconLibrary(IReadOnlySet<string> names)
{
    static readonly Lazy<IconLibrary> DefaultLibrary = new(() => Load(Path.Combine(AppContext.BaseDirectory, "icons", "lucide")));

    public static IconLibrary Default => DefaultLibrary.Value;

    public IReadOnlySet<string> Names { get; } = names;

    public static IconLibrary Load(string directory) =>
        new(Directory.GetFiles(directory, "*.svg").Select(Path.GetFileNameWithoutExtension).ToHashSet()!);

    public bool Contains(string name) => Names.Contains(name);
}
