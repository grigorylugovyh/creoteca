using System.Text.Json;

namespace Creoteca.Poc.Web.Tests;

[Collection("web")]
public class RunsPageTests(WebApp app)
{
    static readonly string[] Seeded =
    [
        Seed("20260101-100000-brief-a00001", "Brief", "seed", 1, "anthropic/claude-haiku-5.5", "succeeded", 0.0011m, true, """{"cta":"Подобрать растение"}"""),
        Seed("20260101-100100-brief-a00002", "Brief", "seed", 2, "deepseek/deepseek-v4.1-flash", "succeeded", 0.0037m, false, """{"cta":"Купить сейчас"}"""),
        Seed("20260101-100200-script-a00003", "Script", "seed", 1, "anthropic/claude-haiku-5.5", "failed", 0.0020m, false, null),
    ];

    static string Seed(string id, string stage, string prompt, int version, string model, string status, decimal cost, bool firstValid, string? output) =>
        JsonSerializer.Serialize(new { id, stage, prompt, version, model, status, cost, firstValid, output });

    void EnsureSeeded()
    {
        foreach (var json in Seeded)
        {
            var s = JsonDocument.Parse(json).RootElement;
            var id = s.GetProperty("id").GetString()!;
            var dir = Path.Combine(app.RunsRoot, id);
            if (Directory.Exists(dir))
                continue;
            Directory.CreateDirectory(dir);
            var firstValid = s.GetProperty("firstValid").GetBoolean();
            var record = new
            {
                schemaVersion = 1,
                runId = id,
                stage = s.GetProperty("stage").GetString(),
                promptName = s.GetProperty("prompt").GetString(),
                promptVersion = s.GetProperty("version").GetInt32(),
                model = s.GetProperty("model").GetString(),
                temperature = 0.4,
                startedAt = DateTimeOffset.ParseExact(id[..15], "yyyyMMdd-HHmmss", null),
                status = s.GetProperty("status").GetString(),
                totalCost = s.GetProperty("cost").GetDecimal(),
                attempts = new[]
                {
                    new { attempt = 1, latencyMs = 1200, inputTokens = 1000, outputTokens = 200, cost = s.GetProperty("cost").GetDecimal(), costSource = "provider", parseOk = true, parseError = (string?)null, errors = firstValid ? Array.Empty<string>() : ["/cta: must not be empty"] },
                },
            };
            File.WriteAllText(Path.Combine(dir, "run.json"), JsonSerializer.Serialize(record));
            if (s.GetProperty("output").GetString() is { } output)
                File.WriteAllText(Path.Combine(dir, "output.json"), output);
        }
    }

    [Fact]
    public async Task ListsRunsAndFiltersByStageAndModel()
    {
        EnsureSeeded();
        var page = await app.OpenAsync("/runs");

        await page.WaitForSelectorAsync("tr[data-run='20260101-100200-script-a00003']");
        Assert.True(await page.Locator("tr[data-run]").CountAsync() >= 3);

        await page.SelectOptionAsync("#stage", "Brief");
        await page.SelectOptionAsync("#prompt", "seed.v1");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('tr[data-run]').length === 1");
        await page.SelectOptionAsync("#prompt", "");
        await page.SelectOptionAsync("#model", "deepseek/deepseek-v4.1-flash");
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('tr[data-run]')].every(r => r.innerText.includes('deepseek') && r.innerText.includes('Brief'))");
        Assert.Contains("seed.v2", await page.Locator("tr[data-run='20260101-100100-brief-a00002']").InnerTextAsync());
    }

    [Fact]
    public async Task ShowsFirstAttemptValidityAndCost()
    {
        EnsureSeeded();
        var page = await app.OpenAsync("/runs");

        var row = page.Locator("tr[data-run='20260101-100100-brief-a00002']");
        await row.WaitForAsync();
        var text = await row.InnerTextAsync();

        Assert.Contains("0.0037", text);
        Assert.Contains("нет", text);
    }

    [Fact]
    public async Task ComparesTwoRunsSideBySide()
    {
        EnsureSeeded();
        var page = await app.OpenAsync("/runs");
        await page.WaitForSelectorAsync("tr[data-run='20260101-100000-brief-a00001']");

        await page.CheckAsync("tr[data-run='20260101-100000-brief-a00001'] input[type=checkbox]");
        await page.CheckAsync("tr[data-run='20260101-100100-brief-a00002'] input[type=checkbox]");

        var compare = page.Locator("#compare");
        await compare.WaitForAsync();
        var text = await compare.InnerTextAsync();
        Assert.Contains("Подобрать растение", text);
        Assert.Contains("Купить сейчас", text);
        Assert.Contains("/cta: must not be empty", text);
    }
}
