using Microsoft.Playwright;

namespace Creoteca.Poc.Web.Tests;

[Collection("web")]
public class VideoLabTests(WebApp app)
{
    [Fact]
    public async Task RunsPipelineStepByStepToMp4()
    {
        var page = await app.OpenAsync("/video-lab");

        await page.SelectOptionAsync("#snapshot", Path.GetFullPath(Repo.Path("fixtures/sites/sample-landing")));
        await page.FillAsync("#materials", "Для офисов выезд агронома в течение недели");
        await page.ClickAsync("#ingest");
        await page.WaitForFunctionAsync("() => document.querySelector('#facts')?.value.includes('Зелёный дом')", null, new() { Timeout = 60_000 });

        await page.ClickAsync("#brief");
        await page.WaitForFunctionAsync("() => document.querySelector('#brief-json')?.value.includes('Подобрать растение')", null, new() { Timeout = 60_000 });
        var brief = await page.InputValueAsync("#brief-json");
        await page.WaitForSelectorAsync("#brief-card:has-text('Чего не хватает')");
        await page.WaitForSelectorAsync("#brief-card:has-text('Растения снова засыхают?')");
        await page.FillAsync("#brief-json", brief.Replace("\"дружелюбный\"", "\"тёплый\""));
        await page.ClickAsync("#save-brief");
        await page.WaitForSelectorAsync("#notice:has-text('Правка сохранена')");

        await page.ClickAsync("#concepts");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('input[name=concept]').length === 3", null, new() { Timeout = 60_000 });
        await page.CheckAsync("input[name=concept][value='1']");

        await page.ClickAsync("#script");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#script-table tr[data-step]').length === 5", null, new() { Timeout = 60_000 });
        await page.WaitForSelectorAsync("#script-card:has-text('Почему ролик сработает')");
        await page.WaitForSelectorAsync("#review-overall:has-text('4.0')");

        await page.ClickAsync("#plan");
        await page.FrameLocator("#preview-frame").Locator("[data-element-id='scene-3-headline']").WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 120_000 });

        await page.Locator("section:has(#render) input[data-duration='45']").CheckAsync();
        await page.WaitForSelectorAsync("[data-skipped='vk-9x16-45s']:has-text('пропущено')");
        await page.Locator("section:has(#render) input[data-duration='45']").UncheckAsync();
        await page.Locator("section:has(#render) input[data-platform='vk']").UncheckAsync();
        await page.Locator("section:has(#render) input[data-format='9x16']").UncheckAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#targets li[data-target]').length === 1");

        await page.ClickAsync("#render");
        var link = page.Locator("#renders a[href$='yandex-direct-1x1-15s.mp4']");
        await link.WaitForAsync(new() { Timeout = 180_000 });
        var response = await app.Http.GetAsync(app.BaseUrl + "/" + await link.GetAttributeAsync("href"));
        Assert.Equal("video/mp4", response.Content.Headers.ContentType?.MediaType);

        var report = await page.Locator("#report").InnerTextAsync();
        Assert.Contains("Brief", report);
        Assert.Contains("human", report);
        Assert.Contains("ScenePlan", report);
        Assert.Contains("Illustration", report);
    }
}
