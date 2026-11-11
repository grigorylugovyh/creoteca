using System.Net;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class IngestTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    const string Model = "deepseek/deepseek-v4.1-flash";

    sealed class RedirectHandler(string location) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri(location);
            return Task.FromResult(response);
        }
    }

    sealed class BytesHandler(int size) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[size]) });
    }

    static UrlGuard PublicGuard => new(host => Task.FromResult(host == "internal.example.com" ? [IPAddress.Parse("10.0.0.5")] : new[] { IPAddress.Parse("93.184.215.14") }));

    static SiteSnapshot Snapshot(string fixture, string url, params SiteAsset[] assets) => new(
        url,
        url,
        DateTimeOffset.Parse("2026-11-01T10:00:00Z"),
        PageExtractor.Extract(File.ReadAllText(Repo.Path($"fixtures/sites/{fixture}/page.html")), new Uri(url)),
        new PageColors("#0F2A1F", "#F4F7F2", "#0F2A1F", ["#7BD389", "#E07A5F"]),
        [.. assets])
    {
        Directory = Repo.Path($"fixtures/sites/{fixture}"),
    };

    static IngestStage Stage(FakeChatClient chat, string? runs = null) =>
        new(new StageRunner(new LlmClient(chat, Catalog), new RunStore(runs ?? Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"))), Prompts);

    const string ProductDraft = """
        {
          "pageType": "landing",
          "brandName": "Зелёный дом",
          "language": "ru",
          "valueProposition": "Крупные растения с доставкой",
          "offers": ["Монстера 80 см"],
          "benefits": ["Керамическое кашпо в комплекте"],
          "audience": ["Владельцы квартир"],
          "tone": "спокойный",
          "prices": [{ "label": "Монстера", "value": 5000, "currency": "RUB", "oldValue": null }],
          "product": { "name": "Монстера", "price": 5000, "oldPrice": null, "currency": "RUB", "features": ["Высота 80 см", "Полутень"] },
          "contacts": [],
          "palette": { "background": "#0F2A1F", "text": "#F4F7F2", "accent": "#7BD389" }
        }
        """;

    const string LandingDraft = """
        {
          "pageType": "landing",
          "brandName": "Зелёный дом",
          "language": "ru",
          "valueProposition": "Растения, которые не нужно спасать",
          "offers": ["Подбор растения под подоконник"],
          "benefits": ["Гарантия 30 дней", "Пересадка в подарок"],
          "audience": ["Занятые горожане"],
          "tone": "дружелюбный",
          "prices": [{ "label": "Доставка", "value": 490, "currency": "RUB", "oldValue": null }],
          "product": null,
          "contacts": ["+7 495 000-00-00"],
          "palette": { "background": "#0F2A1F", "text": "#F4F7F2", "accent": "#7BD389" }
        }
        """;

    [Fact]
    public async Task GuardedHttpBlocksPrivateAddress()
    {
        using var http = new GuardedHttp(PublicGuard, new BytesHandler(10));

        await Assert.ThrowsAsync<BlockedUrlException>(() => http.DownloadAsync(new Uri("http://internal.example.com/x.jpg"), 1000));
    }

    [Fact]
    public async Task GuardedHttpChecksEveryRedirect()
    {
        using var http = new GuardedHttp(PublicGuard, new RedirectHandler("http://internal.example.com/secret"));

        await Assert.ThrowsAsync<BlockedUrlException>(() => http.DownloadAsync(new Uri("https://cdn.example.com/x.jpg"), 1000));
    }

    [Fact]
    public async Task GuardedHttpEnforcesSizeLimit()
    {
        using var http = new GuardedHttp(PublicGuard, new BytesHandler(2000));

        await Assert.ThrowsAsync<InvalidOperationException>(() => http.DownloadAsync(new Uri("https://cdn.example.com/x.jpg"), 1000));
    }

    [Fact]
    public void SnapshotRoundTrips()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"creoteca-snapshot-{Guid.NewGuid():N}");
        var snapshot = Snapshot("sample-landing", "https://green.example.com/", new SiteAsset("image-1", "image", "logo", "images/1.svg", "Зелёный дом", null, null, null)) with { Directory = dir };

        snapshot.Save();
        var loaded = SiteSnapshot.Load(dir);

        Assert.Equal(snapshot.Url, loaded.Url);
        Assert.Equal(dir, loaded.Directory);
        Assert.Equal(snapshot.Page.Headings, loaded.Page.Headings);
        Assert.Equal("logo", Assert.Single(loaded.Assets).Role);
    }

    [Fact]
    public async Task ProductMarkupWinsOverModel()
    {
        var chat = new FakeChatClient(ProductDraft);
        var snapshot = Snapshot("sample-product", "https://shop.example.com/monstera",
            new SiteAsset("image-1", "image", "product", "images/1.jpg", "Монстера", 1200, 1200, null),
            new SiteAsset("video-1", "video", "product", "videos/1.webm", null, 1280, 720, 6.0));

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var facts = result.Value!;
        Assert.Equal("product", facts.PageType);
        Assert.Equal("Зелёный дом", facts.BrandName);
        Assert.Equal("json-ld", facts.Product!.Source);
        Assert.Equal(4990m, facts.Product.Price);
        Assert.Equal(6490m, facts.Product.OldPrice);
        Assert.Equal("Монстера деликатесная 80 см", facts.Product.Name);
        Assert.Equal(["Высота 80 см", "Полутень"], facts.Product.Features);
        Assert.Equal(2, facts.Assets.Count);
        Assert.Equal("#7BD389", facts.Colors.Accent);
        Assert.Contains("Монстера деликатесная", chat.Calls[0].Messages[0].Text);
        Assert.Contains("video-1", chat.Calls[0].Messages[0].Text);
    }

    [Fact]
    public async Task LandingTypeAndLogoComeFromSnapshot()
    {
        var chat = new FakeChatClient(LandingDraft);
        var snapshot = Snapshot("sample-landing", "https://green.example.com/",
            new SiteAsset("image-1", "svg", "logo", "images/1.svg", "Зелёный дом", null, null, null),
            new SiteAsset("image-2", "image", "content", "images/2.jpg", "Монстера в горшке", 1600, 1067, null));

        var result = await Stage(chat).RunAsync(snapshot, Model);

        var facts = result.Value!;
        Assert.Equal("landing", facts.PageType);
        Assert.Null(facts.Product);
        Assert.Equal("image-1", facts.LogoAssetId);
        Assert.Equal(["Гарантия 30 дней", "Пересадка в подарок"], facts.Benefits);
        Assert.Equal(snapshot.Directory, facts.SnapshotDirectory);
    }

    static string WithSegments(string proof) => LandingDraft.Replace("\"palette\":",
        "\"segments\": [ { \"id\": \"segment-1\", \"who\": \"Владельцы офисов\", \"situation\": \"Растения в офисе засыхают\", \"proof\": \"" + proof + "\", \"level\": 3, \"primary\": true } ], \"palette\":");

    [Fact]
    public async Task SegmentsReachFactsWithVerbatimProof()
    {
        var chat = new FakeChatClient(WithSegments("Живут вечно"), WithSegments("Гарантия 30 дней"));
        var snapshot = Snapshot("sample-landing", "https://green.example.com/");

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/segments/0/proof", chat.Calls[1].Messages[2].Text);
        var segment = Assert.Single(result.Value!.Segments!);
        Assert.Equal("Владельцы офисов", segment.Who);
        Assert.Equal(3, segment.Level);
    }

    [Fact]
    public async Task SegmentEntryPriceMustBeOnThePage()
    {
        string Draft(int price) => WithSegments("Гарантия 30 дней").Replace("\"level\": 3,", "\"level\": 3, \"entryPrice\": " + price + ",");
        var chat = new FakeChatClient(Draft(777), Draft(490));
        var snapshot = Snapshot("sample-landing", "https://green.example.com/");

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/segments/0/entryPrice", chat.Calls[1].Messages[2].Text);
        Assert.Equal(490, Assert.Single(result.Value!.Segments!).EntryPrice);
    }

    static string WithFigures(string figures) => LandingDraft.Replace("\"palette\":", "\"figures\": " + figures + ", \"palette\":");

    [Fact]
    public async Task FiguresCarryTheirUnitAndComeFromThePage()
    {
        var bad = WithFigures("""[{ "text": "777 ₽", "kind": "price", "caption": "доставка", "source": "Доставка 777 ₽", "inferredUnit": false }, { "text": "3000", "kind": "price", "caption": "бесплатно от", "source": "бесплатно от 3000", "inferredUnit": false }]""");
        var good = WithFigures("""[{ "text": "490 ₽", "kind": "price", "caption": "доставка", "source": "Доставка 490 ₽", "inferredUnit": false }, { "text": "от 3000 ₽", "kind": "price", "caption": "бесплатная доставка", "source": "бесплатно от 3000", "inferredUnit": false }]""");
        var chat = new FakeChatClient(bad, good);

        var result = await Stage(chat).RunAsync(Snapshot("sample-landing", "https://green.example.com/"), Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/figures/0", fix);
        Assert.Contains("/figures/1/text", fix);
        Assert.Equal(["490 ₽", "от 3000 ₽"], result.Value!.Figures!.Select(f => f.Text));
    }

    [Fact]
    public async Task RoublesInFiguresAreShownWithTheRoubleSign()
    {
        var chat = new FakeChatClient(WithFigures("""[{ "text": "490 руб.", "kind": "price", "caption": "доставка", "source": "Доставка 490 ₽", "inferredUnit": false }]"""));

        var result = await Stage(chat).RunAsync(Snapshot("sample-landing", "https://green.example.com/"), Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("490 ₽", Assert.Single(result.Value!.Figures!).Text);
    }

    [Fact]
    public async Task ExactlyOneSegmentIsPrimary()
    {
        var two = LandingDraft.Replace("\"palette\":",
            "\"segments\": [ { \"id\": \"segment-1\", \"who\": \"Владельцы офисов\", \"situation\": \"Растения в офисе засыхают\", \"proof\": \"Гарантия 30 дней\", \"level\": 3, \"primary\": false }, { \"id\": \"segment-2\", \"who\": \"Новосёлы\", \"situation\": \"Пустой подоконник\", \"proof\": \"Гарантия 30 дней\", \"level\": 3, \"primary\": false } ], \"palette\":");
        var chat = new FakeChatClient(two, two.Replace("\"level\": 3, \"primary\": false }, {", "\"level\": 3, \"primary\": true }, {"));
        var snapshot = Snapshot("sample-landing", "https://green.example.com/");

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/segments: mark exactly one segment as primary", chat.Calls[1].Messages[2].Text);
        Assert.Equal("segment-1", Assert.Single(result.Value!.Segments!, s => s.Primary).Id);
    }

    [Fact]
    public async Task InvalidDraftIsSentBackForFix()
    {
        var chat = new FakeChatClient(LandingDraft.Replace("\"landing\"", "\"blog\"").Replace("#7BD389", "green"), LandingDraft);
        var snapshot = Snapshot("sample-landing", "https://green.example.com/");

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.True(result.Success);
        Assert.Equal(2, chat.Calls.Count);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/pageType", fix);
        Assert.Contains("/palette/accent", fix);
    }

    [Fact]
    public async Task UserMaterialsGoToPromptAndSourceText()
    {
        var chat = new FakeChatClient(LandingDraft);

        var result = await Stage(chat).RunAsync(Snapshot("sample-landing", "https://green.example.com/"), Model, materials: "Для офисов скидка 10% на первый выезд в ноябре");

        Assert.Contains("Для офисов скидка 10%", chat.Calls[0].Messages[0].Text);
        Assert.Contains("Гарантия 30 дней", result.Value!.SourceText);
        Assert.Contains("Для офисов скидка 10%", result.Value.SourceText);
    }

    [Fact]
    public async Task LowContrastPaletteIsSentBack()
    {
        var lowContrast = LandingDraft.Replace("\"background\": \"#0F2A1F\", \"text\": \"#F4F7F2\", \"accent\": \"#7BD389\"", "\"background\": \"#FFFFFF\", \"text\": \"#BBBBBB\", \"accent\": \"#EEEEEE\"");
        var chat = new FakeChatClient(lowContrast, LandingDraft);

        var result = await Stage(chat).RunAsync(Snapshot("sample-landing", "https://green.example.com/"), Model);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/palette/text", fix);
        Assert.Contains("/palette/accent", fix);
    }

    [Fact]
    public async Task BlockedPageFailsWithoutModelCall()
    {
        const string html = """
            <html><head><title>Похоже, нет соединения</title></head>
            <body><div>Похоже, нет соединения</div><div>Выключите VPN, перезагрузите роутер или подключитесь к другой сети</div>
            <button>Обновить страницу</button></body></html>
            """;
        var chat = new FakeChatClient();
        var snapshot = Snapshot("sample-landing", "https://shop.example.com/item") with
        {
            Page = PageExtractor.Extract(html, new Uri("https://shop.example.com/item")),
        };

        var result = await Stage(chat).RunAsync(snapshot, Model);

        Assert.False(result.Success);
        Assert.Empty(chat.Calls);
        Assert.Contains("blocked", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task UsesStructuredOutputSchema()
    {
        var chat = new FakeChatClient(LandingDraft);

        await Stage(chat).RunAsync(Snapshot("sample-landing", "https://green.example.com/"), Model);

        Assert.IsType<Microsoft.Extensions.AI.ChatResponseFormatJson>(chat.Calls[0].Options!.ResponseFormat);
    }
}
