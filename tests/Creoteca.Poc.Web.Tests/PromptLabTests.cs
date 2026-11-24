using System.Text.Json;

namespace Creoteca.Poc.Web.Tests;

[Collection("web")]
public class PromptLabTests(WebApp app)
{
    const string IngestRun = "20260102-100000-ingest-b00001";

    void SeedIngestRun()
    {
        var dir = Path.Combine(app.RunsRoot, IngestRun);
        if (Directory.Exists(dir))
            return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "run.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1, runId = IngestRun, stage = "Ingest", promptName = "default", promptVersion = 1,
            model = "deepseek/deepseek-v4.1-flash", temperature = 0.2, startedAt = DateTimeOffset.Parse("2026-01-02T10:00:00Z"),
            status = "succeeded", totalCost = 0.001m, attempts = Array.Empty<object>(),
        }));
        File.WriteAllText(Path.Combine(dir, "output.json"), JsonSerializer.Serialize(new
        {
            url = "https://green.example.com/", pageType = "landing", brandName = "Зелёный дом", language = "ru",
            valueProposition = "Растения, которые не нужно спасать", offers = Array.Empty<string>(), benefits = new[] { "Гарантия 30 дней", "Пересадка в подарок" },
            audience = new[] { "Занятые горожане" }, tone = "дружелюбный", prices = Array.Empty<object>(), product = (object?)null,
            ctas = new[] { "Подобрать растение" }, contacts = Array.Empty<string>(),
            colors = new { background = "#0F2A1F", text = "#F4F7F2", accent = "#7BD389" }, logoAssetId = (string?)null,
            assets = Array.Empty<object>(), snapshotDirectory = "",
        }));
    }

    const string ScriptRun = "20260102-100000-script-b00002";

    void SeedScriptRun()
    {
        SeedIngestRun();
        var dir = Path.Combine(app.RunsRoot, ScriptRun);
        if (Directory.Exists(dir))
            return;
        Directory.CreateDirectory(dir);
        var fake = Repo.Path("fixtures/fake-llm");
        File.WriteAllText(Path.Combine(dir, "run.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1, runId = ScriptRun, stage = "Script", promptName = "default", promptVersion = 3,
            model = "anthropic/claude-haiku-5.5", temperature = 0.7, startedAt = DateTimeOffset.Parse("2026-01-02T10:00:00Z"),
            status = "succeeded", totalCost = 0.002m, attempts = Array.Empty<object>(),
        }));
        File.WriteAllText(Path.Combine(dir, "input.json"),
            $"{{\"facts\": {File.ReadAllText(Path.Combine(app.RunsRoot, IngestRun, "output.json"))}, \"brief\": {File.ReadAllText(Path.Combine(fake, "brief.txt"))}, \"targetDuration\": 15}}");
        File.WriteAllText(Path.Combine(dir, "output.json"), File.ReadAllText(Path.Combine(fake, "script.txt")));
    }

    const string DirectionRun = "20260102-100000-direction-b00003";

    void SeedDirectionRun()
    {
        SeedScriptRun();
        var dir = Path.Combine(app.RunsRoot, DirectionRun);
        if (Directory.Exists(dir))
            return;
        Directory.CreateDirectory(dir);
        var fake = Repo.Path("fixtures/fake-llm");
        File.WriteAllText(Path.Combine(dir, "run.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1, runId = DirectionRun, stage = "Direction", promptName = "default", promptVersion = 1,
            model = "anthropic/claude-haiku-5.5", temperature = 0.9, startedAt = DateTimeOffset.Parse("2026-01-02T10:00:00Z"),
            status = "succeeded", totalCost = 0.002m, attempts = Array.Empty<object>(),
        }));
        File.WriteAllText(Path.Combine(dir, "input.json"),
            $"{{\"sourceRun\": \"{ScriptRun}\", \"format\": \"9x16\", \"script\": {File.ReadAllText(Path.Combine(fake, "script.txt"))}, \"facts\": {File.ReadAllText(Path.Combine(app.RunsRoot, IngestRun, "output.json"))}, \"brief\": {File.ReadAllText(Path.Combine(fake, "brief.txt"))}}}");
        File.WriteAllText(Path.Combine(dir, "output.json"), File.ReadAllText(Path.Combine(fake, "direction.txt")));
    }

    [Fact]
    public async Task ComposesFromDirectionAndPreviewsInSandbox()
    {
        SeedDirectionRun();
        var page = await app.OpenAsync("/prompt-lab");

        await page.SelectOptionAsync("#stage", "Composition");
        await page.WaitForSelectorAsync($"#input option[value='{DirectionRun}']", new() { State = Microsoft.Playwright.WaitForSelectorState.Attached });
        await page.SelectOptionAsync("#input", DirectionRun);
        await page.CheckAsync("input[data-prompt='default.v24']");
        await page.CheckAsync("input[data-model='anthropic/claude-haiku-5.5']");
        await page.ClickAsync("#run");
        var cell = page.Locator("#results tr[data-cell]:is([data-status=ok], [data-status=failed], [data-status=error])");
        await cell.WaitForAsync(new() { Timeout = 300_000 });
        Assert.True(await cell.GetAttributeAsync("data-status") == "ok", await cell.InnerTextAsync());
        var href = await page.Locator("#results tr[data-status=ok] a.preview").GetAttributeAsync("href");

        var preview = await app.OpenAsync("/" + href);
        await preview.WaitForFunctionAsync("() => document.querySelector('#time').max === '15'", null, new() { Timeout = 30_000 });
        var frame = preview.Frames.Single(f => f.Url.EndsWith("/composition.html"));
        var headline = await frame.EvaluateAsync<string>("() => document.querySelector('[data-role=headline]').textContent");
        var parent = await frame.EvaluateAsync<string>("() => { try { return String(window.parent.document.title); } catch (e) { return 'blocked'; } }");
        await preview.EvalOnSelectorAsync("#time", "e => { e.value = '14'; e.dispatchEvent(new Event('input', { bubbles: true })); }");
        await preview.WaitForFunctionAsync("() => document.querySelector('#time-label').textContent.startsWith('13.99')");
        await frame.WaitForFunctionAsync("() => getComputedStyle(document.querySelector('[data-role=brand]')).opacity === '1'");

        Assert.Equal("Растения снова засыхают?", headline);
        Assert.Equal("blocked", parent);
        Assert.Equal("allow-scripts", await preview.Locator("#preview-frame").GetAttributeAsync("sandbox"));
    }

    [Fact]
    public async Task ComparesTwoPromptsOnTwoModels()
    {
        SeedIngestRun();
        var page = await app.OpenAsync("/prompt-lab");

        await page.SelectOptionAsync("#stage", "Brief");
        await page.WaitForSelectorAsync($"#input option[value='{IngestRun}']", new() { State = Microsoft.Playwright.WaitForSelectorState.Attached });
        await page.SelectOptionAsync("#input", IngestRun);
        await page.CheckAsync("input[data-prompt='default.v1']");
        await page.CheckAsync("input[data-prompt='default.v2']");
        await page.CheckAsync("input[data-model='anthropic/claude-haiku-5.5']");
        await page.CheckAsync("input[data-model='deepseek/deepseek-v4.1-flash']");
        await page.ClickAsync("#run");

        await page.WaitForFunctionAsync("() => document.querySelectorAll('#results tr[data-status=ok]').length === 4", null, new() { Timeout = 30_000 });
        var rows = await page.Locator("#results tr[data-cell]").AllInnerTextsAsync();
        Assert.Equal(4, rows.Count);
        Assert.Contains(rows, r => r.Contains("default.v2") && r.Contains("deepseek/deepseek-v4.1-flash") && r.Contains("0.0001"));
        Assert.Contains(rows, r => r.Contains("default.v1") && r.Contains("anthropic/claude-haiku-5.5") && r.Contains("0.0002"));

        await page.Locator("#results tr[data-cell='default.v2|anthropic/claude-haiku-5.5'] button.details").ClickAsync();
        await page.WaitForSelectorAsync("#results tr.detail pre:has-text('Подобрать растение')");
    }

    [Fact]
    public async Task ReopensPastSession()
    {
        SeedIngestRun();
        var page = await app.OpenAsync("/prompt-lab");
        await page.SelectOptionAsync("#input", IngestRun);
        await page.CheckAsync("input[data-prompt='default.v1']");
        await page.CheckAsync("input[data-model='anthropic/claude-haiku-5.5']");
        await page.ClickAsync("#run");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#results tr[data-status=ok]').length === 1", null, new() { Timeout = 30_000 });

        var reopened = await app.OpenAsync("/prompt-lab");
        var sessionId = await reopened.EvalOnSelectorAsync<string>("#session", "s => s.options[1].value");
        await reopened.SelectOptionAsync("#session", sessionId);

        await reopened.WaitForSelectorAsync("#results tr[data-status=ok]");
    }
}
