using System.Text.Json.Nodes;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Generation.Tests;

public class PlanGeometryTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    const string Judge = "anthropic/claude-sonnet-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    static readonly Creoteca.Render.Capture.RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["9x16"], [15]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

    static readonly SiteFacts Facts = new(
        "https://green.example.com/", "landing", "Зелёный дом", "ru", "Растения, которые не нужно спасать",
        [], ["Гарантия 30 дней"], [], "дружелюбный", [new SitePrice("Доставка", 490, "RUB", null)], null,
        ["Подобрать растение"], [], new SitePalette("#0F2A1F", "#F4F7F2", "#7BD389"), null, [], "");

    static readonly Brief Brief = new(Product: new("Зелёный дом", "Растения с доставкой"), MainOffer: new("Доставка 490 ₽", 490, "RUB"), CallToAction: new("подобрать растение", "Подобрать растение"));

    static readonly VideoScript Script = new("concept-1",
    [
        new("step-1", "hook", "Листья желтеют?", "Жёлтый лист", [], null, 3, "тревога"),
        new("step-2", "offer", "Доставка 490 ₽", "Цена", [], null, 6, "облегчение"),
        new("step-3", "cta", "Подобрать растение", "Бренд и кнопка", [], null, 4, "решимость"),
    ]);

    static JsonObject Placed() => JsonNode.Parse("""
        {
          "metaphor": "Жёлтый лист снова становится зелёным",
          "motif": "лист",
          "mood": "спокойная забота",
          "palette": { "background": "#F4F7F2", "text": "#0F2A1F", "accent": "#3E8E5A", "extra": [] },
          "fonts": { "heading": "Manrope", "body": "Inter" },
          "motion": "мягкие вплывания",
          "signature": "лист зеленеет у цены",
          "devices": [ { "id": "carry", "purpose": "лист связывает боль и решение", "step": "step-1" } ],
          "rhythm": "тихо — цена — финал",
          "structure": "one-scene",
          "storyboard": [
            { "stepId": "step-1", "frame": "лист и вопрос", "transition": "лист зеленеет", "start": 0, "end": 4, "subject": "лист", "scale": "large", "layers": "фон, лист, вопрос", "transitionType": "carry" },
            { "stepId": "step-2", "frame": "цена", "transition": "растворение", "start": 4, "end": 10, "subject": "цена", "scale": "large", "layers": "фон, цена", "transitionType": "crossfade" },
            { "stepId": "step-3", "frame": "призыв", "transition": "финал", "start": 10, "end": 15, "subject": "призыв", "scale": "medium", "layers": "фон, призыв", "transitionType": "hold" }
          ],
          "elements": [
            { "id": "hook-title", "what": "заголовок", "text": "Листья желтеют?", "role": "headline", "font": "heading", "fontSize": 80, "maxLines": 2, "layer": 3, "box": { "x": 120, "y": 320, "w": 740, "h": 200 }, "purpose": "ситуация", "highlights": null, "place": "верх", "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [], "exit": { "at": 3.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "leaf", "what": "жёлтый лист", "text": null, "role": null, "font": null, "fontSize": null, "maxLines": null, "layer": 1, "box": { "x": 300, "y": 640, "w": 480, "h": 480 }, "purpose": "проблема", "highlights": null, "place": "центр", "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [ { "at": 3, "what": "зеленеет", "box": null, "duration": null } ], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "price", "what": "цена", "text": "Доставка 490 ₽", "role": "offer", "font": "heading", "fontSize": 72, "maxLines": 1, "layer": 3, "box": { "x": 120, "y": 1200, "w": 740, "h": 100 }, "purpose": "оффер", "highlights": null, "place": "низ", "enter": { "at": 4.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "price-line", "what": "линия под ценой", "text": null, "role": null, "font": null, "fontSize": null, "maxLines": null, "layer": 2, "box": { "x": 120, "y": 1310, "w": 500, "h": 8 }, "purpose": "подчёркивает цену", "highlights": "price", "place": "под ценой", "enter": { "at": 5, "how": "прорисовывается", "duration": 0.5 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "cta", "what": "призыв", "text": "Подобрать растение", "role": "cta", "font": "body", "fontSize": 64, "maxLines": 1, "layer": 3, "box": { "x": 120, "y": 1200, "w": 740, "h": 100 }, "purpose": "призыв", "highlights": null, "place": "низ", "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null },
            { "id": "site", "what": "адрес сайта", "text": "green.example.com", "role": "contact", "font": "body", "fontSize": 48, "maxLines": 1, "layer": 3, "box": { "x": 120, "y": 1320, "w": 740, "h": 70 }, "purpose": "контакт", "highlights": null, "place": "под призывом", "enter": { "at": 10.4, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null }
          ]
        }
        """)!.AsObject();

    static JsonObject Element(JsonObject plan, string id) => plan["elements"]!.AsArray().Select(e => e!.AsObject()).Single(e => (string?)e["id"] == id);

    static async Task<(StageResult<CreativeDirection> Result, FakeChatClient Chat)> Run(params string[] replies) => await Reviewed(null, replies);

    static async Task<(StageResult<CreativeDirection> Result, FakeChatClient Chat)> Reviewed(string? reviewModel, params string[] replies) =>
        await RunWith(Facts, reviewModel, replies);

    static Task<(StageResult<CreativeDirection> Result, FakeChatClient Chat)> RunWith(SiteFacts facts, string? reviewModel, params string[] replies) =>
        RunWithBrief(facts, Brief, reviewModel, replies);

    static async Task<(StageResult<CreativeDirection> Result, FakeChatClient Chat)> RunWithBrief(SiteFacts facts, Brief brief, string? reviewModel, params string[] replies)
    {
        var chat = new FakeChatClient(replies);
        var stage = new DirectionStage(new StageRunner(new LlmClient(chat, Catalog), new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"))), Prompts);
        return (await stage.RunAsync(facts, brief, Script, "9x16", "run-script", Model, target: Target, judgeModel: Judge, reviewModel: reviewModel), chat);
    }

    [Fact]
    public async Task FinaleShowsTheSiteLogoAndAContact()
    {
        var facts = Facts with { LogoAssetId = "image-1", Assets = [new SiteAsset("image-1", "image", "logo", "images/1.png", "Зелёный дом", 176, 40, null)] };
        var finished = Placed();
        var elements = finished["elements"]!.AsArray();
        elements.RemoveAt(5);
        elements.Add(JsonNode.Parse("""{ "id": "logo", "what": "логотип сайта image-1", "text": null, "role": null, "font": null, "fontSize": null, "maxLines": null, "layer": 3, "box": { "x": 120, "y": 1040, "w": 352, "h": 80 }, "purpose": "бренд", "highlights": null, "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null }"""));
        elements.Add(JsonNode.Parse("""{ "id": "phone", "what": "телефон", "text": "+7 495 000-00-00", "role": "contact", "font": "body", "fontSize": 48, "maxLines": 1, "layer": 3, "box": { "x": 120, "y": 1320, "w": 740, "h": 70 }, "purpose": "контакт", "highlights": null, "enter": { "at": 10.4, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null }"""));

        var bare = Placed();
        bare["elements"]!.AsArray().RemoveAt(5);
        var (result, chat) = await RunWithBrief(facts, Brief with { Contacts = new(null, ["+7 495 000-00-00"], [], []) }, null, bare.ToJsonString(), finished.ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("image-1", prompt);
        Assert.Contains("+7 495 000-00-00", prompt);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("logo image-1", fix);
        Assert.Contains("contact", fix);
    }

    static readonly BriefContacts AllContacts = new("green.example.com", ["+7 495 000-00-00", "+7 495 111-11-11"], ["hello@green.example.com"], ["t.me/green"]);

    static JsonObject WithPhone(JsonObject plan, string text = "+7 495 000-00-00")
    {
        plan["elements"]!.AsArray().Add(JsonNode.Parse($$"""{ "id": "phone", "what": "телефон", "text": "{{text}}", "role": "contact", "font": "body", "fontSize": 40, "maxLines": 1, "layer": 3, "box": { "x": 120, "y": 1392, "w": 740, "h": 48 }, "purpose": "контакт", "highlights": null, "enter": { "at": 10.6, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null }"""));
        return plan;
    }

    [Fact]
    public async Task FinaleShowsTheSiteAndThePhoneOnly()
    {
        var (result, chat) = await RunWithBrief(Facts, Brief with { Contacts = AllContacts }, null, Placed().ToJsonString(), WithPhone(Placed()).ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("- green.example.com", prompt);
        Assert.Contains("- +7 495 000-00-00", prompt);
        Assert.DoesNotContain("hello@green.example.com", prompt);
        Assert.DoesNotContain("t.me/green", prompt);
        Assert.DoesNotContain("111-11-11", prompt);
        Assert.Contains("+7 495 000-00-00", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task OtherContactsStayOutOfTheVideo()
    {
        var (result, chat) = await RunWithBrief(Facts, Brief with { Contacts = AllContacts }, null, WithPhone(Placed(), "t.me/green").ToJsonString(), WithPhone(Placed()).ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("t.me/green", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task NoContactIsRequiredWhenTheBriefHasNone()
    {
        var bare = Placed();
        bare["elements"]!.AsArray().RemoveAt(5);

        var (result, chat) = await RunWithBrief(Facts, Brief with { Contacts = new(null, [], [], []) }, null, bare.ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task LogoIsNotBlownUpBeyondTwiceItsPixels()
    {
        var facts = Facts with { LogoAssetId = "image-1", Assets = [new SiteAsset("image-1", "image", "logo", "images/1.png", "Зелёный дом", 176, 40, null)] };
        var big = Placed();
        big["elements"]!.AsArray().Add(JsonNode.Parse("""{ "id": "logo", "what": "логотип image-1", "text": null, "role": null, "font": null, "fontSize": null, "maxLines": null, "layer": 3, "box": { "x": 120, "y": 1040, "w": 700, "h": 160 }, "purpose": "бренд", "highlights": null, "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null }"""));
        var fine = Placed();
        fine["elements"]!.AsArray().Add(JsonNode.Parse("""{ "id": "logo", "what": "логотип image-1", "text": null, "role": null, "font": null, "fontSize": null, "maxLines": null, "layer": 3, "box": { "x": 120, "y": 1040, "w": 352, "h": 80 }, "purpose": "бренд", "highlights": null, "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null }"""));

        var (result, chat) = await RunWith(facts, null, big.ToJsonString(), fine.ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("352", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task PhoneIsNotMistakenForAFigureThatSharesANumber()
    {
        var facts = Facts with { Figures = [new SiteFigure("490 ₽", "price", "доставка", "Доставка 490 ₽", false), new SiteFigure("50–500 тыс. руб.", "range", "реально взыскать", "реально взыскать 50–500 тыс. руб.", false)] };
        var brief = Brief with { Contacts = new("green.example.com", ["8 (800) 500-01-96"], [], []) };
        var plan = WithPhone(Placed(), "8 (800) 500-01-96");
        Element(plan, "price")["text"] = "490 ₽";

        var (result, chat) = await RunWithBrief(facts, brief, null, plan.ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task FigureStandsAloneWithItsUnit()
    {
        var facts = Facts with { Figures = [new SiteFigure("490 ₽", "price", "доставка", "Доставка 490 ₽", false)] };
        var glued = Placed();
        var alone = Placed();
        Element(alone, "price")["text"] = "490 ₽";
        var claims = """{ "claims": [{ "stepId": "price", "supported": true, "reason": "" }] }""";

        var (result, chat) = await RunWith(facts, null, glued.ToJsonString(), alone.ToJsonString(), claims);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/elements/2/text", fix);
        Assert.Contains("\"490 ₽\"", fix);
        Assert.Contains("- 490 ₽ — доставка", chat.Calls[0].Messages[0].Text);
        Assert.Equal("figure", result.Value!.Elements![2].Font);
        Assert.Contains("[data-id=\"price\"] { position: absolute !important; left: 120px !important; top: 1200px !important; width: 740px !important; height: 100px !important; margin: 0 !important; box-sizing: border-box !important; z-index: 3 !important; padding: 0 !important; font-family: \"Unbounded\"", PlanLayout.Css(result.Value));
    }

    static string PlanReview(int score) => $$"""{ "score": {{score}}, "comment": "лист теряется", "fixes": {{(score >= 4 ? "[]" : """[{ "target": "#leaf", "problem": "лист мелкий и висит в пустоте", "fix": "сделай лист вдвое крупнее, рядом с вопросом" }]""")}} }""";

    [Fact]
    public async Task WireframeReviewIsAReportAndDoesNotSendThePlanBack()
    {
        var (result, chat) = await Reviewed(Judge, Placed().ToJsonString(), PlanReview(2));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains(chat.Calls[1].Messages[0].Contents, c => c is Microsoft.Extensions.AI.DataContent { MediaType: "image/png" });
        Assert.Contains(result.Warnings!, w => w.Contains("2/5"));
        Assert.Contains(result.Warnings!, w => w.Contains("сделай лист вдвое крупнее"));
    }

    [Fact]
    public async Task WireframeReviewerKnowsTheHardRules()
    {
        var (_, chat) = await Reviewed(Judge, Placed().ToJsonString(), PlanReview(5));

        var rules = Creoteca.Render.Validation.HardRules.Text(Creoteca.Render.Validation.HardRules.Plan(Target));
        Assert.Contains(rules, chat.Calls[0].Messages[0].Text);
        Assert.Contains(rules, chat.Calls[1].Messages[0].Text);
    }

    [Fact]
    public async Task ArtDirectorGetsEveryNumberWithItsWords()
    {
        var (_, chat) = await Run(Placed().ToJsonString());

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("- Доставка 490 ₽\n", prompt);
        Assert.Contains("отдельный элемент", prompt);
    }

    [Fact]
    public async Task GoodWireframeReviewKeepsThePlan()
    {
        var (result, chat) = await Reviewed(Judge, Placed().ToJsonString(), PlanReview(5));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
    }

    static async Task<string> FixAfter(Action<JsonObject> breakIt)
    {
        var broken = Placed();
        breakIt(broken);
        var (result, chat) = await Run(broken.ToJsonString(), Placed().ToJsonString());
        Assert.True(result.Success, string.Join("; ", result.Errors));
        return chat.Calls[1].Messages[2].Text!;
    }

    [Fact]
    public async Task PlacedPlanIsAccepted()
    {
        var (result, chat) = await Run(Placed().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Equal(740, result.Value!.Elements![0].Box!.W);
    }

    [Fact]
    public async Task PlanNeedsNoFieldsThatTheBoxReplaced()
    {
        var plan = Placed();
        foreach (var element in plan["elements"]!.AsArray())
            element!.AsObject().Remove("place");
        foreach (var beat in plan["storyboard"]!.AsArray())
            foreach (var field in new[] { "subject", "scale", "layers" })
                beat!.AsObject().Remove(field);

        var (result, chat) = await Run(plan.ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.DoesNotContain("\"place\"", chat.Calls[0].Messages[0].Text);
        Assert.Equal(DirectionStage.MaxOutputTokens, chat.Calls[0].Options!.MaxOutputTokens);
        Assert.True(DirectionStage.MaxOutputTokens >= 64000);
    }

    [Fact]
    public async Task TextStaysInTheSafeZoneAndLargeEnough()
    {
        var fix = await FixAfter(p =>
        {
            Element(p, "hook-title")["box"]!["h"] = 1300;
            Element(p, "price")["fontSize"] = 30;
        });

        Assert.Contains("/elements/0/box", fix);
        Assert.Contains("safe zone", fix);
        Assert.Contains("/elements/2/fontSize", fix);
    }

    [Fact]
    public async Task TextsShownTogetherDoNotOverlap()
    {
        var fix = await FixAfter(p => Element(p, "cta")["enter"]!["at"] = 9);

        Assert.Contains("#cta", fix);
        Assert.Contains("#price", fix);
        Assert.Contains("overlap", fix);
    }

    [Fact]
    public async Task ElementAwayForAWhileDoesNotClashWithWhatIsShownMeanwhile()
    {
        var plan = Placed();
        Element(plan, "cta")["enter"]!["at"] = 9;
        Element(plan, "price")["gaps"] = JsonNode.Parse("""[{ "from": 8.8, "to": 9.9 }]""");

        var (result, chat) = await Run(plan.ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Equal(8.8, result.Value!.Elements![2].Gaps![0].From);
    }

    [Fact]
    public void NumberAndCurrencyAreMeasuredAsOneWord()
    {
        var element = new PlanElement("sum", "сумма", "козырь", null, new(0, "стоит", 0), Text: "в среднем 41 543 ₽", Box: new(120, 400, 400, 200), Font: "heading", FontSize: 60, MaxLines: 2);

        var spec = PlanGeometry.Specs([element], new("Manrope", "Inter")).Single().Spec;

        Assert.Equal("в среднем 41 543 ₽", spec.Text);
    }

    [Fact]
    public async Task ShapeOnAHigherLayerDoesNotCoverText()
    {
        var fix = await FixAfter(p =>
        {
            Element(p, "leaf")["layer"] = 4;
            Element(p, "leaf")["box"]!["y"] = 300;
        });

        Assert.Contains("#leaf", fix);
        Assert.Contains("covers", fix);
    }

    [Fact]
    public async Task TextFitsItsBoxMeasuredWithTheVideoFont()
    {
        var fix = await FixAfter(p =>
        {
            Element(p, "hook-title")["box"]!["w"] = 120;
            Element(p, "hook-title")["maxLines"] = 1;
        });

        Assert.Contains("/elements/0", fix);
        Assert.Contains("does not fit", fix);
    }

    static async Task<CreativeDirection> RepairedByCode(Action<JsonObject> breakIt)
    {
        var broken = Placed();
        breakIt(broken);
        var (result, chat) = await Run(broken.ToJsonString());
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        return result.Value!;
    }

    [Fact]
    public async Task CodeSlowsDownMovesThatAreTooFastForThePlatforms()
    {
        var plan = await RepairedByCode(p =>
        {
            Element(p, "leaf")["changes"]![0]!["box"] = JsonNode.Parse("""{ "x": 300, "y": 1200, "w": 480, "h": 480 }""");
            Element(p, "leaf")["changes"]![0]!["duration"] = 0.3;
            Element(p, "price")["enter"]!["dy"] = 900;
        });

        Assert.True(plan.Elements![1].Changes![0].Duration >= 560 / (0.5 * 1920) * Creoteca.Render.Validation.HardRules.EasePeak);
        Assert.True(plan.Elements[2].Enter.Duration >= 900 / (0.5 * 1920) * Creoteca.Render.Validation.HardRules.EasePeak);
    }

    [Fact]
    public async Task CodeShrinksTheFontOfTextThatDoesNotFitItsBox()
    {
        var plan = await RepairedByCode(p =>
        {
            Element(p, "hook-title")["box"]!["w"] = 500;
            Element(p, "hook-title")["maxLines"] = 1;
        });

        Assert.InRange(plan.Elements![0].FontSize!.Value, 40, 79);
    }

    [Fact]
    public async Task CodeLetsATextEnterAfterTheOneLeavingItsPlace()
    {
        var plan = await RepairedByCode(p => Element(p, "cta")["enter"]!["at"] = 9.5);

        Assert.Equal(9.9, plan.Elements![4].Enter.At, 2);
    }

    [Fact]
    public async Task CodeLetsAShapeMoveOverATextAfterTheTextLeaves()
    {
        var plan = await RepairedByCode(p =>
        {
            Element(p, "leaf")["layer"] = 4;
            Element(p, "leaf")["changes"]!.AsArray().Add(JsonNode.Parse("""{ "at": 3.5, "what": "подъезжает к вопросу", "box": { "x": 300, "y": 400, "w": 480, "h": 480 }, "duration": 0.4 }"""));
        });

        Assert.Equal(3.9, plan.Elements![1].Changes![1].At, 2);
    }

    static PlanElement Text(string id, string text, PlanBox box, double enter, double size = 44, int layer = 5, PlanMove? exit = null, List<PlanChange>? changes = null) =>
        new(id, id, "смысл", null, new(enter, "появляется", 0.7), exit, changes, text, Box: box, Font: "heading", FontSize: size, MaxLines: 2, Layer: layer);

    [Fact]
    public void MovingTextIsCheckedWhereItIsNotAlongItsWholePath()
    {
        var badge = Text("badge", "Найдено", new(600, 424, 260, 56), 0, changes: [new(6.8, "едет", new(560, 704, 260, 56), 1.8)]);
        var title = Text("title", "Ищем нарушения", new(120, 380, 700, 140), 7.7, 60, 6);

        var errors = PlanGeometry.Check([badge, title], Target, 15, new Dictionary<int, Creoteca.Render.Capture.TextLayout>());

        Assert.DoesNotContain(errors, e => e.Contains("overlap"));
    }

    [Fact]
    public void CodeNudgesAFewPixelsOfOverlapAway()
    {
        var badge = Text("badge", "Найдено", new(600, 704, 260, 56), 0);
        var offer = Text("offer", "Бесплатная консультация", new(120, 560, 700, 150), 10.6, 60, 6);

        var repaired = PlanGeometry.Repair([badge, offer], Target, []);

        Assert.True(repaired[1].Box!.Y < 560);
        Assert.DoesNotContain(PlanGeometry.Check(repaired, Target, 15, new Dictionary<int, Creoteca.Render.Capture.TextLayout>()), e => e.Contains("overlap"));
    }

    [Fact]
    public async Task CodeMovesABoxThatSticksOutOfTheSafeZoneInside()
    {
        var plan = await RepairedByCode(p => Element(p, "hook-title")["box"]!["y"] = 260);

        Assert.Equal(288, plan.Elements![0].Box!.Y);
    }

    [Fact]
    public async Task PlanTextsBeyondTheScriptAreCheckedAgainstTheSite()
    {
        var extra = Placed();
        var badge = Element(extra, "price").DeepClone().AsObject();
        badge["id"] = "badge";
        badge["text"] = "Навсегда";
        badge["box"] = JsonNode.Parse("""{ "x": 120, "y": 1000, "w": 740, "h": 100 }""");
        extra["elements"]!.AsArray().Add(badge);
        var claims = """{ "claims": [{ "stepId": "badge", "supported": false, "reason": "на сайте нет обещания навсегда" }] }""";

        var (result, chat) = await Run(extra.ToJsonString(), claims);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        Assert.Equal(Judge, chat.Calls[1].Options!.ModelId);
        Assert.Contains("- badge: Навсегда", chat.Calls[1].Messages[0].Text);
        Assert.Contains(result.Warnings!, w => w.Contains("на сайте нет обещания навсегда"));
    }

    [Fact]
    public async Task RewordedScriptLineIsANoteNotARetry()
    {
        var plan = Placed();
        Element(plan, "price")["text"] = "Доставка дёшево";

        var (result, chat) = await Run(plan.ToJsonString(), """{ "claims": [{ "stepId": "price", "supported": true, "reason": "" }] }""");

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains(result.Warnings!, w => w.Contains("word for word"));
    }

    [Fact]
    public async Task EveryPlanCheckHasARuleInThePrompt()
    {
        var source = File.ReadAllText(Repo.Path("src/Creoteca.Generation/Stages/DirectionStage.cs"));
        var codes = System.Text.RegularExpressions.Regex.Matches(source, @"Fail\(""([a-z.]+)""").Select(m => m.Groups[1].Value).ToHashSet();

        var (_, chat) = await Run(Placed().ToJsonString());

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.True(codes.Count >= 10, string.Join(", ", codes));
        foreach (var code in codes)
            Assert.Contains(DirectionStage.Rules(Target, 15).Single(r => r.Code == code).Text, prompt);
    }
}
