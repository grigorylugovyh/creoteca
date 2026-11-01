namespace Creoteca.Generation.Tests;

static class Repo
{
    public static string Root { get; } = FindRoot();

    public static string Path(string relative) => System.IO.Path.Combine(Root, relative);

    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Creoteca.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Creoteca.slnx not found");
    }
}
