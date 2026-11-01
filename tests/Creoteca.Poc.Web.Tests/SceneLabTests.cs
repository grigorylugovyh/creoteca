using System.Net;

namespace Creoteca.Poc.Web.Tests;

[Collection("web")]
public class SceneLabTests(WebApp app)
{
    static async Task OpenFixture(Microsoft.Playwright.IPage page, string name)
    {
        await page.SelectOptionAsync("#source", $"fixtures|{name}");
        await page.ClickAsync("#open");
        await page.WaitForFunctionAsync("() => document.querySelector('#document').value.includes('schemaVersion')");
    }

    static Task SetTime(Microsoft.Playwright.IPage page, double seconds) =>
        page.EvalOnSelectorAsync("#time", "(e, v) => { e.value = v; e.dispatchEvent(new Event('input', { bubbles: true })); }", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public async Task ShowsFixtureInPlayerPreview()
    {
        var page = await app.OpenAsync("/scene-lab");
        await OpenFixture(page, "logo-cta.json");

        await page.ClickAsync("#show");

        await page.FrameLocator("#preview-frame").Locator("[data-element-id='scene-1-cta']").WaitForAsync(new() { State = Microsoft.Playwright.WaitForSelectorState.Attached });
        await page.WaitForFunctionAsync("() => document.querySelector('#time').max === '15'");
    }

    [Fact]
    public async Task SeekMovesPlayerTime()
    {
        var page = await app.OpenAsync("/scene-lab");
        await OpenFixture(page, "logo-cta.json");
        await page.ClickAsync("#show");
        await page.WaitForFunctionAsync("() => document.querySelector('#time').max === '15'");

        await SetTime(page, 0);
        var start = await page.FrameLocator("#preview-frame").Locator("[data-element-id='scene-1-cta']").EvaluateAsync<string>("e => getComputedStyle(e).opacity");
        await SetTime(page, 3);
        await page.WaitForFunctionAsync("() => document.querySelector('#preview-frame').contentWindow.document.querySelector(\"[data-element-id='scene-1-cta']\") && getComputedStyle(document.querySelector('#preview-frame').contentWindow.document.querySelector(\"[data-element-id='scene-1-cta']\")).opacity === '1'");

        Assert.Equal("0", start);
    }

    [Fact]
    public async Task ValidDocumentHasNoErrors()
    {
        var page = await app.OpenAsync("/scene-lab");
        await OpenFixture(page, "logo-cta.json");

        await page.ClickAsync("#validate");

        await page.WaitForSelectorAsync("#errors:has-text('Ошибок нет')", new() { Timeout = 60_000 });
    }

    [Fact]
    public async Task ErrorsShowDocumentPaths()
    {
        var page = await app.OpenAsync("/scene-lab");
        await OpenFixture(page, "logo-cta.json");
        var json = await page.InputValueAsync("#document");
        await page.FillAsync("#document", json.Replace("\"Заказать\"", "\"Заказать прямо сейчас со скидкой\""));

        await page.ClickAsync("#validate");

        await page.WaitForSelectorAsync("#errors:has-text('/scenes/0/slots/cta/text')", new() { Timeout = 60_000 });
    }

    [Fact]
    public async Task SafeZoneOverlayFollowsTarget()
    {
        var page = await app.OpenAsync("/scene-lab");
        await OpenFixture(page, "logo-cta.json");
        await page.SelectOptionAsync("#platform", "vk");
        await page.SelectOptionAsync("#format", "9x16");
        await page.CheckAsync("#safe-zones");
        await page.ClickAsync("#show");

        var zone = await page.WaitForSelectorAsync("#safe-zone");
        var style = await zone!.GetAttributeAsync("style");

        Assert.Contains("top: 15%", style);
        Assert.Contains("bottom: 25%", style);
    }

    [Theory]
    [InlineData("/preview/fixtures/player.html", HttpStatusCode.OK)]
    [InlineData("/preview/fixtures/doc/assets/leaf-logo.svg", HttpStatusCode.OK)]
    [InlineData("/preview/fixtures/fonts/inter/inter-latin-400-normal.woff2", HttpStatusCode.OK)]
    [InlineData("/preview/fixtures/doc/..%5C..%5CCLAUDE.md", HttpStatusCode.NotFound)]
    [InlineData("/preview/fixtures/secret.txt", HttpStatusCode.NotFound)]
    [InlineData("/preview/not-a-run/doc/assets/leaf-logo.svg", HttpStatusCode.NotFound)]
    public async Task PreviewServesOnlyPlayerAndProjectFiles(string path, HttpStatusCode expected)
    {
        var response = await app.Http.GetAsync(app.BaseUrl + path);

        Assert.Equal(expected, response.StatusCode);
    }
}
