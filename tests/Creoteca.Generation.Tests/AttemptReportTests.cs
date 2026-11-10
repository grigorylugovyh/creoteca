using Creoteca.Generation.Runs;

namespace Creoteca.Generation.Tests;

public class AttemptReportTests
{
    static AttemptRecord Attempt(int n, decimal cost, params string[] errors) => new(n, 1000, 100, 100, cost, "usage", true, null, errors);

    static RunRecord Run(string stage, params AttemptRecord[] attempts) =>
        new(1, $"run-{Guid.NewGuid():N}", stage, "default", 1, "m", 0.7, DateTimeOffset.Now, "ok", attempts.Sum(a => a.Cost), [.. attempts]);

    [Fact]
    public void ReportCountsFirstTryShareWastedCostAndReasons()
    {
        var runs = new[]
        {
            Run("Direction", Attempt(1, 0.5m, "/elements/2: \"x\" does not fit its box"), Attempt(2, 0.3m, "the art director looked at the wireframe of this plan: 2/5", "#sum: мелко → крупнее"), Attempt(3, 0.4m)),
            Run("Direction", Attempt(1, 0.6m)),
            Run("Composition", Attempt(1, 0.3m, "#price: text.contrast at 3 s")),
        };

        var report = AttemptReport.Summary(runs);

        Assert.Contains("Direction: 2 runs, first try 50%, 2.0 attempts on average, $1.80, retries $0.70", report);
        Assert.Contains("text.fit 1", report);
        Assert.Contains("review 2", report);
        Assert.Contains("Composition: 1 runs, first try 0%", report);
        Assert.Contains("text.contrast 1", report);
    }
}
