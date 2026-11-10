using System.Text;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Render.Validation;

public sealed record CorpusResult(string Path, IReadOnlyList<ValidationError> Errors, string? Skipped = null);

public static class LintCorpus
{
    const int Examples = 3;

    public static async Task<List<CorpusResult>> LintAsync(IEnumerable<(string Path, string Platform)> compositions, PlatformProfiles profiles)
    {
        var results = new List<CorpusResult>();
        foreach (var (path, platform) in compositions)
        {
            var composition = Composition.Parse(File.ReadAllText(path));
            var target = RenderTargets.Resolve(new Targets([platform], [composition.Format], [composition.Duration]), profiles).Targets.SingleOrDefault();
            if (target is null)
            {
                results.Add(new(path, [], $"{platform} does not take {composition.Format} {composition.Duration} s"));
                continue;
            }
            try
            {
                await using var session = await PlayerSession.OpenCompositionAsync(composition, Path.GetDirectoryName(path)!, target);
                results.Add(new(path, await CompositionLinter.LintAsync(session, composition)));
            }
            catch (Exception e)
            {
                results.Add(new(path, [], e.Message));
            }
        }
        return results;
    }

    public static string Summary(IReadOnlyList<CorpusResult> results)
    {
        var linted = results.Where(r => r.Skipped is null).ToList();
        var text = new StringBuilder($"{linted.Count} compositions, {linted.Count(r => r.Errors.Count == 0)} clean, {results.Count - linted.Count} skipped\n");
        foreach (var rule in linted.SelectMany(r => r.Errors.Select(e => e.Code).Distinct().Select(code => (code, r.Path))).GroupBy(x => x.code).OrderByDescending(g => g.Count()))
        {
            text.AppendLine($"{rule.Key}: {rule.Count()}");
            foreach (var (_, path) in rule.Take(Examples))
                text.AppendLine($"  {path}: {linted.First(r => r.Path == path).Errors.First(e => e.Code == rule.Key).Message}");
        }
        foreach (var skipped in results.Where(r => r.Skipped is not null))
            text.AppendLine($"skipped {skipped.Path}: {skipped.Skipped}");
        return text.ToString();
    }
}
