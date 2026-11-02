using System.Text.RegularExpressions;
using Creoteca.Render.Capture;

namespace Creoteca.Poc.Web;

public sealed record SceneSource(string Scope, string File, string Label)
{
    public string Value => $"{Scope}|{File}";
}

public sealed partial class Workspace(IConfiguration config)
{
    public string Root { get; } = config["Creoteca:Root"] ?? FindRoot();

    public string RunsRoot => config["Creoteca:RunsRoot"] ?? Path.Combine(Root, "runs");

    public string PromptsRoot => config["Creoteca:PromptsRoot"] ?? Path.Combine(Root, "prompts");

    public string SitesRoot => Path.Combine(Root, "fixtures", "sites");

    public string ScenesRoot => Path.Combine(Root, "fixtures", "scenes");

    public string? ProjectRoot(string scope)
    {
        if (scope == "fixtures")
            return ScenesRoot;
        if (!RunId().IsMatch(scope))
            return null;
        var project = Path.Combine(RunsRoot, scope, "project");
        return Directory.Exists(project) ? project : null;
    }

    public string? DocumentPath(SceneSource source) =>
        source.Scope == "fixtures"
            ? PlayerFiles.Resolve(ScenesRoot, source.File)
            : ProjectRoot(source.Scope) is { } project ? PlayerFiles.Resolve(project, source.File) : null;

    public IReadOnlyList<SceneSource> SceneSources()
    {
        var fixtures = Directory.GetFiles(ScenesRoot, "*.json")
            .Select(f => new SceneSource("fixtures", Path.GetFileName(f), $"fixtures/{Path.GetFileName(f)}"));
        var runs = Directory.Exists(RunsRoot)
            ? Directory.GetDirectories(RunsRoot)
                .Where(d => File.Exists(Path.Combine(d, "project", "document.json")))
                .OrderByDescending(Path.GetFileName)
                .Select(d => new SceneSource(Path.GetFileName(d), "document.json", $"runs/{Path.GetFileName(d)}"))
            : [];
        return fixtures.Concat(runs).ToList();
    }

    public static IResult Preview(string scope, string path, Workspace workspace)
    {
        if (PlayerFiles.Read(path) is { } player)
            return Results.File(player.Bytes, player.ContentType);
        string? full = null;
        if (path.StartsWith("doc/") && workspace.ProjectRoot(scope) is { } project)
            full = PlayerFiles.Resolve(project, path["doc/".Length..]);
        else if (path.StartsWith("assets/") && workspace.ProjectRoot(scope) is { } compositionProject)
            full = PlayerFiles.Resolve(compositionProject, path);
        else if (path.StartsWith("fonts/") || path.StartsWith("icons/"))
            full = PlayerFiles.Resolve(PlayerFiles.LibraryRoot, path);
        return full is null ? Results.NotFound() : Results.File(full, PlayerFiles.ContentTypeOf(full), enableRangeProcessing: true);
    }

    static string FindRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Creoteca.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }

    [GeneratedRegex(@"^\d{8}-\d{6}-[a-z]+-[0-9a-f]{6}$")]
    private static partial Regex RunId();
}
