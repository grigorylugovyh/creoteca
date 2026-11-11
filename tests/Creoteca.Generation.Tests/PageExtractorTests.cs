using Creoteca.Generation.Ingest;

namespace Creoteca.Generation.Tests;

public class PageExtractorTests
{
    static PageFacts Landing() =>
        PageExtractor.Extract(File.ReadAllText(Repo.Path("fixtures/sites/sample-landing/page.html")), new Uri("https://green.example.com/"));

    static PageFacts Product() =>
        PageExtractor.Extract(File.ReadAllText(Repo.Path("fixtures/sites/sample-product/page.html")), new Uri("https://shop.example.com/monstera"));

    [Fact]
    public void SocialLinksAreFoundEvenWithoutText()
    {
        var html = """
            <a href="https://t.me/vosmaya_zapoved" class="tellegramm"></a>
            <a href="https://vk.com/vosmaya_zapoved/" class="vkontakte"></a>
            <a href="https://t.me/vosmaya_zapoved" target="_blank"></a>
            <a href="https://vk.com/share.php?url=x">поделиться</a>
            <a href="https://example.com/about">о нас</a>
            """;

        Assert.Equal(["t.me/vosmaya_zapoved", "vk.com/vosmaya_zapoved"], PageExtractor.Socials(html));
    }

    [Fact]
    public void LandingTextsAndMeta()
    {
        var page = Landing();

        Assert.Equal("Зелёный дом — растения с доставкой", page.Title);
        Assert.StartsWith("Подбираем комнатные растения", page.Description);
        Assert.Equal("ru", page.Language);
        Assert.Equal("#0F2A1F", page.ThemeColor);
        Assert.Equal("unknown", page.PageType);
        Assert.Null(page.Product);
        Assert.Equal(["Растения, которые не нужно спасать", "Почему мы", "Доставка 490 ₽, бесплатно от 3000 ₽"], page.Headings);
        Assert.Contains("Подобрать растение", page.Ctas);
        Assert.Contains("Заказать звонок", page.Ctas);
        Assert.Contains("Гарантия 30 дней", page.Text);
        Assert.Contains("+7 495 000-00-00", page.Text);
        Assert.DoesNotContain("секретный трекер", page.Text);
        Assert.DoesNotContain("color: red", page.Text);
        Assert.DoesNotContain("Включите JavaScript", page.Text);
    }

    [Fact]
    public void LandingImagesLogoAndVideo()
    {
        var page = Landing();

        var logo = Assert.Single(page.Images, i => i.Role == "logo");
        Assert.Equal("https://green.example.com/img/logo.svg", logo.Url);
        Assert.Contains(page.Images, i => i.Url == "https://green.example.com/img/hero-1600.jpg" && i.Alt == "Монстера в горшке");
        Assert.DoesNotContain(page.Images, i => i.Url.EndsWith("hero-small.jpg"));
        Assert.Contains(page.Images, i => i.Url == "https://green.example.com/img/lazy-greenhouse.jpg");
        Assert.Contains(page.Images, i => i.Url == "https://green.example.com/media/og-cover.jpg");
        Assert.Equal(["https://green.example.com/apple-touch-icon.png", "https://green.example.com/favicon.ico"], page.Icons);
        Assert.Equal(["https://green.example.com/media/greenhouse.mp4"], page.Videos);
    }

    [Fact]
    public void ProductFromJsonLdGraph()
    {
        var page = Product();

        Assert.Equal("product", page.PageType);
        var product = page.Product!;
        Assert.Equal("json-ld", product.Source);
        Assert.Equal("Монстера деликатесная 80 см", product.Name);
        Assert.Equal(4990m, product.Price);
        Assert.Equal("RUB", product.Currency);
        Assert.Equal("InStock", product.Availability);
        Assert.Equal(4.8, product.Rating);
        Assert.Equal(126, product.ReviewCount);
        Assert.Equal(6490m, product.OldPrice);
        Assert.Equal(
            ["https://cdn.example.com/p/monstera-1.jpg", "https://shop.example.com/p/monstera-2.jpg", "https://cdn.example.com/p/monstera-3.jpg"],
            product.Images);
        Assert.Equal(["https://shop.example.com/video/monstera.mp4"], product.Videos);
        Assert.All(product.Images, url => Assert.Contains(page.Images, i => i.Url == url && i.Role == "product"));
        Assert.Contains("https://shop.example.com/video/monstera.mp4", page.Videos);
    }

    [Fact]
    public void ProductFromMicrodata()
    {
        const string html = """
            <html><body>
            <div itemscope itemtype="https://schema.org/Product">
              <h1 itemprop="name">Фикус Бенджамина</h1>
              <img itemprop="image" src="/f/ficus.jpg">
              <div itemprop="offers" itemscope itemtype="https://schema.org/Offer">
                <span itemprop="price" content="1290.50">1 290,50 ₽</span>
                <meta itemprop="priceCurrency" content="RUB">
                <link itemprop="availability" href="https://schema.org/OutOfStock">
              </div>
            </div>
            </body></html>
            """;

        var product = PageExtractor.Extract(html, new Uri("https://shop.example.com/ficus")).Product!;

        Assert.Equal("microdata", product.Source);
        Assert.Equal("Фикус Бенджамина", product.Name);
        Assert.Equal(1290.50m, product.Price);
        Assert.Equal("RUB", product.Currency);
        Assert.Equal("OutOfStock", product.Availability);
        Assert.Equal(["https://shop.example.com/f/ficus.jpg"], product.Images);
    }

    [Fact]
    public void ProductFromOpenGraph()
    {
        const string html = """
            <html><head>
            <meta property="og:type" content="product">
            <meta property="og:title" content="Кактус">
            <meta property="og:image" content="https://shop.example.com/cactus.jpg">
            <meta property="product:price:amount" content="1 590">
            <meta property="product:price:currency" content="RUB">
            </head><body></body></html>
            """;

        var page = PageExtractor.Extract(html, new Uri("https://shop.example.com/cactus"));

        Assert.Equal("product", page.PageType);
        Assert.Equal("open-graph", page.Product!.Source);
        Assert.Equal("Кактус", page.Product.Name);
        Assert.Equal(1590m, page.Product.Price);
    }

    [Theory]
    [InlineData("4 990 ₽", 4990)]
    [InlineData("4 990,00 руб.", 4990)]
    [InlineData("1,290.50", 1290.50)]
    [InlineData("от 590", 590)]
    public void ParsesPrices(string text, decimal expected)
    {
        Assert.Equal(expected, PageExtractor.ParsePrice(text));
    }

    [Fact]
    public void FindsImagesLinkingToOtherPages()
    {
        const string html = """
            <html><body>
              <a href="/tovar/geto-v2/zoom.jpg"><img src="/a.jpg" alt="Футболка / GETO v2"></a>
              <a href="https://shop.example.com/tovar/geto-v2/#reviews"><img src="/b.jpg" alt="Отзыв"></a>
              <a href="/tovar/itadori/"><picture><img src="/c.jpg" alt="Футболка / ITADORI"></picture></a>
              <a href="https://other.example.com/x/"><img src="/d.jpg" alt="Партнёр"></a>
              <img src="/e.png" alt="Схема размеров">
            </body></html>
            """;

        var alts = PageExtractor.LinkedImageAlts(html, new Uri("https://shop.example.com/tovar/geto-v2/"));

        Assert.Equal(["Футболка / ITADORI"], alts);
    }
}
