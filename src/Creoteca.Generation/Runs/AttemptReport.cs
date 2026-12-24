using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Creoteca.Generation.Runs;

public static partial class AttemptReport
{
    public static string Summary(IEnumerable<RunRecord> runs)
    {
        var text = new StringBuilder();
        foreach (var stage in runs.Where(r => r.Attempts.Count > 0).GroupBy(r => r.Stage).OrderBy(g => g.Key))
        {
            var list = stage.ToList();
            var first = list.Count(r => r.Attempts.Count == 1 && r.Attempts[0].Errors.Count == 0 && r.Attempts[0].ParseOk);
            var retries = list.Sum(r => r.Attempts.Skip(1).Sum(a => a.Cost));
            text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{stage.Key}: {list.Count} runs, first try {100 * first / list.Count}%, {list.Average(r => r.Attempts.Count):0.0} attempts on average, ${list.Sum(r => r.TotalCost):0.00}, retries ${retries:0.00}"));
            var reasons = list.SelectMany(r => r.Attempts).SelectMany(a => a.ParseError is { } p ? [p] : a.Errors).Select(Reason).GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key);
            foreach (var reason in reasons)
                text.AppendLine($"  {reason.Key} {reason.Count()}");
        }
        return text.ToString();
    }

    static string Reason(string error) => error switch
    {
        _ when Code().Match(error) is { Success: true } m => m.Value,
        _ when error.Contains("does not fit") => "text.fit",
        _ when error.Contains("safe zone") => "safeZone.violation",
        _ when error.Contains("frame heights per second") => "motion.fast",
        _ when error.Contains("changes size") || error.Contains("scales from") => "motion.zoom",
        _ when error.Contains("overlap") => "text.overlap",
        _ when error.Contains("covers") => "text.covered",
        _ when error.Contains("must be at least") => "text.small",
        _ when error.Contains("art director looked") || error.Contains(" → ") => "review",
        _ when error.Contains("the script text") => "script.reading",
        _ when error.Contains("code blocks") || error.Contains("not valid JSON") => "format",
        _ when error.StartsWith("Check failed") => "crash",
        _ when error.Contains("show only what the site says") => "claim",
        _ when error.StartsWith("finale") => "finale.offer",
        _ => error.Length > 60 ? error[..60] : error,
    };

    [GeneratedRegex(@"\b(?:composition|text|safeZone|offer|motion|shape|layout)\.[a-zA-Z]+\b")]
    private static partial Regex Code();
}
