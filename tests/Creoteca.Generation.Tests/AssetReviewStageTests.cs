using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Tests;

public class AssetReviewStageTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));

    const string Reply = """
        {
          "assets": [
            { "id": "image-1", "description": "Чёрная футболка спереди с принтом персонажа аниме", "verdict": "keep", "reason": null, "risk": "licensed-character" },
            { "id": "image-2", "description": "Фото товара с водяным знаком фотостока поперёк кадра", "verdict": "reject", "reason": "watermark", "risk": null }
          ]
        }
        """;

    static AssetReviewStage Stage(FakeChatClient chat) =>
        new(new StageRunner(new LlmClient(chat, Catalog), new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"))), Prompts);

    static async Task<SiteSnapshot> Snapshot(params (string Id, string Args)[] images)
    {
        var dir = AssetScreenTests.Folder();
        var assets = new List<SiteAsset>();
        foreach (var (id, args) in images)
            assets.Add(new SiteAsset(id, "image", "product", await AssetScreenTests.Image(dir, $"{id}.jpg", args), "Футболка", 800, 800, null));
        return new SiteSnapshot("https://shop.example/", "https://shop.example/", DateTimeOffset.Parse("2026-11-03T10:00:00Z"),
            PageExtractor.Extract("<html><head><title>Футболка | Shop</title></head><body></body></html>", new Uri("https://shop.example/")),
            new PageColors("#FFFFFF", "#000000", null, []), assets) { Directory = dir };
    }

    const string Sharp = "-f lavfi -i testsrc2=size=800x800";
    const string Blurred = "-f lavfi -i testsrc2=size=800x800 -vf gblur=sigma=6";

    [Fact]
    public async Task PhotoWithAFaceIsRejectedWhateverTheVerdict()
    {
        var snapshot = await Snapshot(("image-1", Sharp), ("image-2", Sharp));
        var chat = new FakeChatClient("""
            {
              "assets": [
                { "id": "image-1", "description": "Мужчина в кепке у ограды, портрет по пояс", "verdict": "keep", "reason": null, "risk": null, "face": true },
                { "id": "image-2", "description": "Мужчина со спины за двумя мониторами", "verdict": "keep", "reason": null, "risk": null, "face": false }
              ]
            }
            """);

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("image-2", Assert.Single(result.Value!.Assets).Id);
        Assert.StartsWith("real-person", result.Value.Rejected.Single(r => r.Id == "image-1").Reason);
        Assert.Contains("видно лицо человека", chat.Calls[0].Messages[0].Text);
    }

    [Fact]
    public async Task KeepsDescribedAssetsAndRecordsRejections()
    {
        var snapshot = await Snapshot(("image-1", Sharp), ("image-2", Sharp), ("image-3", Blurred));
        var chat = new FakeChatClient(Reply);

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var kept = Assert.Single(result.Value!.Assets);
        Assert.Equal("image-1", kept.Id);
        Assert.Equal("Чёрная футболка спереди с принтом персонажа аниме", kept.Description);
        Assert.Equal("licensed-character", kept.Risk);
        Assert.Null(kept.Backdrop);
        Assert.Equal(["image-2", "image-3"], result.Value.Rejected.Select(r => r.Id).Order());
        Assert.StartsWith("watermark", result.Value.Rejected.Single(r => r.Id == "image-2").Reason);
        Assert.StartsWith("blurry", result.Value.Rejected.Single(r => r.Id == "image-3").Reason);
        Assert.Equal(2, chat.Calls[0].Messages.SelectMany(m => m.Contents).OfType<DataContent>().Count());
    }

    [Fact]
    public async Task MissingAssetIsSentBackForFix()
    {
        var snapshot = await Snapshot(("image-1", Sharp), ("image-2", Sharp));
        const string partial = """{ "assets": [{ "id": "image-1", "description": "Футболка", "verdict": "keep", "reason": null, "risk": null }] }""";
        var chat = new FakeChatClient(partial, Reply);

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains("image-2", chat.Calls[1].Messages.Last().Text);
    }

    [Fact]
    public async Task UnknownRejectReasonIsSentBackForFix()
    {
        var snapshot = await Snapshot(("image-1", Sharp), ("image-2", Sharp));
        var chat = new FakeChatClient(Reply.Replace("\"watermark\"", "\"ugly\""), Reply);

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("ugly", chat.Calls[1].Messages.Last().Text);
    }

    [Fact]
    public async Task NoModelCallWhenNothingPassesScreening()
    {
        var snapshot = await Snapshot(("image-1", Blurred));
        var chat = new FakeChatClient();

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success);
        Assert.Empty(chat.Calls);
        Assert.Empty(result.Value!.Assets);
        Assert.Equal("image-1", Assert.Single(result.Value.Rejected).Id);
    }

    [Fact]
    public async Task OtherProductsOnProductPageAreRejectedWithoutModel()
    {
        var snapshot = await Snapshot(("image-1", Sharp), ("image-2", Sharp));
        const string html = """
            <html><head><title>Футболка / GETO v2</title>
            <script type="application/ld+json">{ "@type": "Product", "name": "Футболка / GETO v2", "offers": { "price": "3590", "priceCurrency": "RUB" } }</script>
            </head><body>
              <img src="/geto.jpg" alt="Футболка">
              <a href="/tovar/itadori/"><img src="/itadori.jpg" alt="Футболка / ITADORI"></a>
            </body></html>
            """;
        await File.WriteAllTextAsync(Path.Combine(snapshot.Directory, "page.html"), html);
        snapshot = snapshot with
        {
            Page = PageExtractor.Extract(html, new Uri("https://shop.example/tovar/geto/")),
            Assets = [snapshot.Assets[0], snapshot.Assets[1] with { Role = "content", Alt = "Футболка / ITADORI" }],
        };
        const string reply = """{ "assets": [{ "id": "image-1", "description": "Футболка GETO v2 спереди", "verdict": "keep", "reason": null, "risk": null }] }""";
        var chat = new FakeChatClient(reply);

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(["image-1"], result.Value!.Assets.Select(a => a.Id));
        Assert.StartsWith("other product", Assert.Single(result.Value.Rejected).Reason);
        Assert.Single(chat.Calls[0].Messages.SelectMany(m => m.Contents).OfType<DataContent>());
    }
}
