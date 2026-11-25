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

    const string Layout = """
        .safe { display: flex; flex-direction: column; justify-content: center; gap: 3cqh; padding: 4cqw; }
        [data-slot="hook-title"] { font-size: 8cqw; }
        [data-slot="leaf"] { width: 30cqw; aspect-ratio: 1; }
        [data-slot="price"] { font-size: 7cqw; }
        [data-slot="price-line"] { width: 30cqw; height: 0.6cqw; flex-shrink: 0; }
        [data-slot="cta"] { font-size: 6cqw; }
        [data-slot="site"], [data-slot="phone"] { font-size: 4.5cqw; }
        [data-slot="logo"] { width: 32cqw; aspect-ratio: 176 / 40; }
        [data-slot="badge"] { font-size: 5cqw; }
        """;

    static JsonObject Placed() => JsonNode.Parse($$"""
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
            { "stepId": "step-1", "frame": "лист и вопрос", "transition": "лист зеленеет", "start": 0, "end": 4, "transitionType": "carry" },
            { "stepId": "step-2", "frame": "цена", "transition": "растворение", "start": 4, "end": 10, "transitionType": "crossfade" },
            { "stepId": "step-3", "frame": "призыв", "transition": "финал", "start": 10, "end": 15, "transitionType": "hold" }
          ],
          "layout": {{System.Text.Json.JsonSerializer.Serialize(Layout)}},
          "elements": [
            { "id": "hook-title", "what": "заголовок", "text": "Листья желтеют?", "role": "headline", "font": "heading", "maxLines": 2, "layer": 3, "bleed": false, "attachTo": null, "purpose": "ситуация", "highlights": null, "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [], "exit": { "at": 3.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "leaf", "what": "жёлтый лист", "text": null, "role": null, "font": null, "maxLines": null, "layer": 1, "bleed": false, "attachTo": null, "purpose": "проблема", "highlights": null, "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [ { "at": 3, "what": "зеленеет" } ], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "price", "what": "цена", "text": "Доставка 490 ₽", "role": "offer", "font": "heading", "maxLines": 1, "layer": 3, "bleed": false, "attachTo": null, "purpose": "оффер", "highlights": null, "enter": { "at": 4.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "price-line", "what": "линия под ценой", "text": null, "role": null, "font": null, "maxLines": null, "layer": 2, "bleed": false, "attachTo": null, "purpose": "подчёркивает цену", "highlights": "price", "enter": { "at": 5, "how": "прорисовывается", "duration": 0.5 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 }, "gaps": null },
            { "id": "cta", "what": "призыв", "text": "Подобрать растение", "role": "cta", "font": "body", "maxLines": 1, "layer": 3, "bleed": false, "attachTo": null, "purpose": "призыв", "highlights": null, "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null, "gaps": null },
            { "id": "site", "what": "адрес сайта", "text": "green.example.com", "role": "contact", "font": "body", "maxLines": 1, "layer": 3, "bleed": false, "attachTo": null, "purpose": "контакт", "highlights": null, "enter": { "at": 10.4, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null, "gaps": null }
          ]
        }
        """)!.AsObject();

    static JsonObject Element(JsonObject plan, string id) => plan["elements"]!.AsArray().Select(e => e!.AsObject()).Single(e => (string?)e["id"] == id);

    static JsonObject WithLayout(JsonObject plan, string css)
    {
        plan["layout"] = (string)plan["layout"]! + "\n" + css;
        return plan;
    }

    static JsonNode Finale(string id, string what, string? text, double enter) => JsonNode.Parse($$"""
        { "id": "{{id}}", "what": "{{what}}", "text": {{(text is null ? "null" : $"\"{text}\"")}}, "role": {{(text is null ? "null" : "\"contact\"")}}, "font": {{(text is null ? "null" : "\"body\"")}}, "maxLines": {{(text is null ? "null" : "1")}}, "layer": 3, "bleed": false, "attachTo": null, "purpose": "финал", "highlights": null, "enter": { "at": {{enter.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null, "gaps": null }
        """)!;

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

    static readonly SiteFacts WithLogo = Facts with { LogoAssetId = "image-1", Assets = [new SiteAsset("image-1", "image", "logo", "images/1.png", "Зелёный дом", 176, 40, null)], SnapshotDirectory = Snapshot() };

    static string Snapshot()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"creoteca-site-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(directory, "images"));
        File.WriteAllBytes(Path.Combine(directory, "images", "1.png"), Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII="));
        return directory;
    }

    [Fact]
    public async Task FinaleShowsTheSiteLogoAndAContact()
    {
        var finished = Placed();
        var elements = finished["elements"]!.AsArray();
        elements.RemoveAt(5);
        elements.Add(Finale("logo", "логотип сайта image-1", null, 10.2));
        elements.Add(Finale("phone", "телефон", "+7 495 000-00-00", 10.4));
        var bare = Placed();
        bare["elements"]!.AsArray().RemoveAt(5);

        var (result, chat) = await RunWithBrief(WithLogo, Brief with { Contacts = new(null, ["+7 495 000-00-00"], [], []) }, null, bare.ToJsonString(), finished.ToJsonString());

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
        plan["elements"]!.AsArray().Add(Finale("phone", "телефон", text, 10.6));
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
    public async Task LogoIsNotBlownUpBeyondTwiceItsPixelsInAnyFormat()
    {
        var big = WithLayout(Placed(), "[data-slot=\"logo\"] { width: 65cqw; }");
        big["elements"]!.AsArray().Add(Finale("logo", "логотип image-1", null, 10.2));
        var fine = Placed();
        fine["elements"]!.AsArray().Add(Finale("logo", "логотип image-1", null, 10.2));

        var (result, chat) = await RunWith(WithLogo, null, big.ToJsonString(), fine.ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("[9x16]", fix);
        Assert.Contains("352", fix);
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
    }

    static string PlanReview(int score) => $$"""{ "score": {{score}}, "comment": "лист теряется", "fixes": {{(score >= 4 ? "[]" : """[{ "target": "#leaf", "problem": "лист мелкий и висит в пустоте", "fix": "сделай лист вдвое крупнее, рядом с вопросом" }]""")}} }""";

    [Fact]
    public async Task WireframeReviewIsAReportAndDoesNotSendThePlanBack()
    {
        var (result, chat) = await Reviewed(Judge, Placed().ToJsonString(), PlanReview(2), PlanReview(2));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(3, chat.Calls.Count);
        Assert.Contains(chat.Calls[1].Messages[0].Contents, c => c is Microsoft.Extensions.AI.DataContent { MediaType: "image/png" });
        Assert.Contains(result.Warnings!, w => w.Contains("2/5"));
        Assert.Contains(result.Warnings!, w => w.Contains("сделай лист вдвое крупнее"));
    }

    [Fact]
    public async Task WireframeReviewerKnowsTheHardRules()
    {
        var (_, chat) = await Reviewed(Judge, Placed().ToJsonString(), PlanReview(5), PlanReview(5));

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
    public async Task ArtDirectorKnowsTheSafeZoneOfEachFormat()
    {
        var (_, chat) = await Run(Placed().ToJsonString());

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains(".safe в 9x16 — 70cqw × 60cqh", prompt);
        Assert.Contains(".safe в 1x1 — 80cqw × 60cqh", prompt);
    }

    [Fact]
    public async Task ArtDirectorDesignsForTheSquareWithLittleTextPerStep()
    {
        var (_, chat) = await Run(Placed().ToJsonString());

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("основной кадр — квадрат 1:1", prompt);
        Assert.Contains("не больше трёх надписей", prompt);
    }

    [Fact]
    public async Task GoodWireframeReviewKeepsThePlan()
    {
        var (result, chat) = await Reviewed(Judge, Placed().ToJsonString(), PlanReview(5), PlanReview(5));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(3, chat.Calls.Count);
    }

    [Fact]
    public async Task PlanAsksForGenerousOutputAndNoRetiredFields()
    {
        var (result, chat) = await Run(Placed().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.DoesNotContain("\"place\"", chat.Calls[0].Messages[0].Text);
        Assert.Equal(DirectionStage.MaxOutputTokens, chat.Calls[0].Options!.MaxOutputTokens);
        Assert.True(DirectionStage.MaxOutputTokens >= 64000);
    }

    [Fact]
    public async Task PlanWithoutALayoutIsSentBack()
    {
        var bare = Placed();
        bare.Remove("layout");

        var (result, chat) = await Run(bare.ToJsonString(), Placed().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/layout", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task SmallTextIsRaisedToTheMinimumByCode()
    {
        var (result, chat) = await Run(WithLayout(Placed(), "[data-slot=\"price\"] { font-size: 2.5cqw; }").ToJsonString(), Placed().ToJsonString());

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    static JsonObject Boxes() => JsonNode.Parse("""
        {
          "metaphor": "лист", "motif": "лист", "mood": "забота",
          "palette": { "background": "#F4F7F2", "text": "#0F2A1F", "accent": "#3E8E5A", "extra": [] },
          "fonts": { "heading": "Manrope", "body": "Inter" },
          "motion": "мягко", "signature": "лист", "devices": [],
          "storyboard": [
            { "stepId": "step-1", "frame": "лист и вопрос", "transition": "", "start": 0, "end": 4 },
            { "stepId": "step-2", "frame": "цена", "transition": "", "start": 4, "end": 10 },
            { "stepId": "step-3", "frame": "призыв", "transition": "", "start": 10, "end": 15 }
          ],
          "elements": [
            { "id": "hook-title", "what": "заголовок", "text": "Листья желтеют?", "role": "headline", "font": "heading", "fontSize": 80, "maxLines": 2, "layer": 3, "box": { "x": 120, "y": 320, "w": 740, "h": 200 }, "purpose": "ситуация", "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [], "exit": { "at": 3.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "leaf", "what": "жёлтый лист", "layer": 1, "box": { "x": 300, "y": 640, "w": 480, "h": 480 }, "purpose": "проблема", "enter": { "at": 0, "how": "стоит", "duration": 0 }, "changes": [ { "at": 3, "what": "зеленеет", "box": null, "duration": null } ], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "price", "what": "цена", "text": "Доставка 490 ₽", "role": "offer", "font": "heading", "fontSize": 72, "maxLines": 1, "layer": 3, "box": { "x": 120, "y": 1200, "w": 740, "h": 100 }, "purpose": "оффер", "enter": { "at": 4.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "price-line", "what": "линия", "layer": 2, "box": { "x": 120, "y": 1310, "w": 500, "h": 8 }, "purpose": "подчёркивает цену", "highlights": "price", "enter": { "at": 5, "how": "прорисовывается", "duration": 0.5 }, "changes": [], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
            { "id": "cta", "what": "призыв", "text": "Подобрать растение", "role": "cta", "font": "body", "fontSize": 64, "maxLines": 1, "layer": 3, "box": { "x": 120, "y": 1200, "w": 740, "h": 100 }, "purpose": "призыв", "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 }, "changes": [], "exit": null }
          ]
        }
        """)!.AsObject();

    static CreativeDirection RepairedByCode(Action<JsonObject> breakIt)
    {
        var broken = Boxes();
        breakIt(broken);
        var direction = JsonReply.Parse<CreativeDirection>(broken.ToJsonString()).Value!;
        return direction with { Elements = PlanGeometry.Repair(direction.Elements!, Target, []) };
    }

    [Fact]
    public void CodeSlowsDownMovesThatAreTooFastForThePlatforms()
    {
        var plan = RepairedByCode(p =>
        {
            Element(p, "leaf")["changes"]![0]!["box"] = JsonNode.Parse("""{ "x": 300, "y": 1200, "w": 480, "h": 480 }""");
            Element(p, "leaf")["changes"]![0]!["duration"] = 0.3;
            Element(p, "price")["enter"]!["dy"] = 900;
        });

        Assert.True(plan.Elements![1].Changes![0].Duration >= 560 / (0.5 * 1920) * Creoteca.Render.Validation.HardRules.EasePeak);
        Assert.True(plan.Elements[2].Enter.Duration >= 900 / (0.5 * 1920) * Creoteca.Render.Validation.HardRules.EasePeak);
    }

    [Fact]
    public void CodeLetsATextEnterAfterTheOneLeavingItsPlace()
    {
        var plan = RepairedByCode(p => Element(p, "cta")["enter"]!["at"] = 9.5);

        Assert.Equal(9.9, plan.Elements![4].Enter.At, 2);
    }

    [Fact]
    public void CodeLetsAShapeMoveOverATextAfterTheTextLeaves()
    {
        var plan = RepairedByCode(p =>
        {
            Element(p, "leaf")["layer"] = 4;
            Element(p, "leaf")["changes"]!.AsArray().Add(JsonNode.Parse("""{ "at": 3.5, "what": "подъезжает к вопросу", "box": { "x": 300, "y": 400, "w": 480, "h": 480 }, "duration": 0.4 }"""));
        });

        Assert.Equal(3.9, plan.Elements![1].Changes![1].At, 2);
    }

    [Fact]
    public void TextOutsideTheSafeZoneIsReportedNotPulledOntoOtherTexts()
    {
        var plan = RepairedByCode(p => Element(p, "hook-title")["box"]!["y"] = 260);

        Assert.Equal(260, plan.Elements![0].Box!.Y);
        Assert.Contains(PlanGeometry.Check(plan.Elements, Target, 15), e => e.Contains("#hook-title") && e.Contains("safe zone") && e.Contains("make the step's content smaller in this format"));
    }

    [Fact]
    public void ShortMoveThatCrossesAnEnteringTextFades()
    {
        var label = Text("label", "Выездная консультация", new(120, 974, 740, 62), 8, changes: [AdaptivePlan.Move(10.2, "step-5", new(120, 974, 740, 62), new(120, 1144, 740, 62), Target)]);
        var terms = Text("terms", "Стоимость определяется индивидуально", new(120, 1050, 740, 80), 10.4);

        var repaired = PlanGeometry.Repair([label, terms], Target, []);

        Assert.Null(label.Changes![0].Fade);
        Assert.True(repaired[0].Changes![0].Fade);
        Assert.Empty(PlanGeometry.Check(repaired, Target, 15));
    }

    static PlanElement Text(string id, string text, PlanBox box, double enter, double size = 44, int layer = 5, PlanMove? exit = null, List<PlanChange>? changes = null) =>
        new(id, id, "смысл", null, new(enter, "появляется", 0.7), exit, changes, text, Box: box, Font: "heading", FontSize: size, MaxLines: 2, Layer: layer);

    [Fact]
    public void ShapeOnAHigherLayerDoesNotCoverText()
    {
        var title = Text("title", "Ищем нарушения", new(120, 380, 700, 140), 0, 60, 5);
        var leaf = new PlanElement("leaf", "лист", "проблема", null, new(0, "стоит", 0), Box: new(120, 400, 700, 700), Layer: 6);

        var errors = PlanGeometry.Check([title, leaf], Target, 15);

        Assert.Contains(errors, e => e.Contains("#leaf") && e.Contains("covers"));
    }

    [Fact]
    public void TextCoveredByAShapeIsLiftedAboveIt()
    {
        var title = Text("title", "Ищем нарушения", new(120, 380, 700, 140), 0, 60, 5);
        var leaf = new PlanElement("leaf", "лист", "проблема", null, new(0, "стоит", 0), Box: new(120, 400, 700, 700), Layer: 6);
        var notes = new List<string>();

        var repaired = PlanGeometry.Repair([title, leaf], Target, notes);

        Assert.Equal(7, repaired.Single(e => e.Id == "title").Layer);
        Assert.Empty(PlanGeometry.Check(repaired, Target, 15));
        Assert.Contains(notes, n => n.Contains("#title") && n.Contains("#leaf"));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(4)]
    public void LogoAndTextDoNotShareSpaceAtAnyLayer(int layer)
    {
        var offer = Text("offer", "Бесплатная консультация", new(120, 380, 700, 140), 0, 60, 5);
        var logo = new PlanElement("logo", "логотип", "бренд", null, new(0, "стоит", 0), Box: new(120, 360, 520, 200), Layer: layer, MaxWidth: 520);
        var notes = new List<string>();

        var errors = PlanGeometry.Check(PlanGeometry.Repair([offer, logo], Target, notes), Target, 15);

        Assert.Contains(errors, e => e.Contains("#logo") && e.Contains("#offer") && e.Contains("small picture"));
        Assert.DoesNotContain(notes, n => n.Contains("lifted"));
    }

    [Fact]
    public void SmallIconUnderTextIsAnErrorButAMarkOnItIsNot()
    {
        var icon = new PlanElement("icon", "значок", "суть", null, new(0, "стоит", 0), Box: new(120, 400, 300, 300), Layer: 1);
        var title = Text("title", "Ищем нарушения", new(120, 380, 700, 140), 0, 60, 5);
        var mark = Text("mark", "КОПИЯ", new(140, 420, 200, 60), 0, 44, 5) with { AttachTo = "icon" };

        var errors = PlanGeometry.Check([icon, title, mark], Target, 15);

        Assert.Contains(errors, e => e.Contains("#icon") && e.Contains("#title") && e.Contains("attachTo"));
        Assert.DoesNotContain(errors, e => e.Contains("#icon") && e.Contains("#mark"));
    }

    [Fact]
    public void StrikeAttachedToItsTextMayLieOnIt()
    {
        var range = Text("range", "10 тыс. – 10 млн ₽", new(120, 380, 700, 140), 0, 60, 3);
        var strike = new PlanElement("strike", "зачёркивание", "снять ориентир", null, new(0, "стоит", 0), Box: new(120, 420, 700, 60), Layer: 4, AttachTo: "range");

        Assert.Empty(PlanGeometry.Check(PlanGeometry.Repair([range, strike], Target, []), Target, 15));
    }

    [Fact]
    public void MinimumFontFollowsTheRole()
    {
        Assert.Equal(40, PlanGeometry.MinimumFont(Text("t", "Ищем", new(0, 0, 1, 1), 0), Target), 1);
        Assert.Equal(44, PlanGeometry.MinimumFont(Text("t", "от 4 000 ₽", new(0, 0, 1, 1), 0) with { Role = "offer" }, Target), 1);
        Assert.Equal(28, PlanGeometry.MinimumFont(Text("t", "Бюро", new(0, 0, 1, 1), 0) with { Role = "kicker" }, Target), 1);
    }

    [Fact]
    public void MovingTextIsCheckedWhereItIsNotAlongItsWholePath()
    {
        var badge = Text("badge", "Найдено", new(600, 424, 260, 56), 0, changes: [new(6.8, "едет", new(560, 704, 260, 56), 1.8)]);
        var title = Text("title", "Ищем нарушения", new(120, 380, 700, 140), 7.7, 60, 6);

        var errors = PlanGeometry.Check([badge, title], Target, 15);

        Assert.DoesNotContain(errors, e => e.Contains("overlap"));
    }

    [Fact]
    public void LongMoveBetweenStepsFadesInsteadOfFlyingThroughTheFrame()
    {
        var far = AdaptivePlan.Move(12.5, "step-6", new(120, 1200, 740, 60), new(120, 350, 740, 60), Target);
        var near = AdaptivePlan.Move(12.5, "step-6", new(120, 1200, 740, 60), new(120, 1150, 740, 60), Target);
        var label = Text("label", "Выездная консультация", new(120, 1200, 740, 60), 8, changes: [far]);
        var site = Text("site", "3-day.ru", new(120, 800, 740, 60), 12.6);

        var repaired = PlanGeometry.Repair([label, site], Target, []);

        Assert.True(far.Fade);
        Assert.Null(near.Fade);
        Assert.Equal(AdaptivePlan.MoveSeconds, repaired[0].Changes![0].Duration);
        Assert.Empty(PlanGeometry.Check(repaired, Target, 15));
    }

    [Fact]
    public void CodeNudgesAFewPixelsOfOverlapAway()
    {
        var badge = Text("badge", "Найдено", new(600, 704, 260, 56), 0);
        var offer = Text("offer", "Бесплатная консультация", new(120, 560, 700, 150), 10.6, 60, 6);

        var repaired = PlanGeometry.Repair([badge, offer], Target, []);

        Assert.True(repaired[1].Box!.Y < 560);
        Assert.DoesNotContain(PlanGeometry.Check(repaired, Target, 15), e => e.Contains("overlap"));
    }

    [Fact]
    public async Task PlanTextsBeyondTheScriptAreCheckedAgainstTheSite()
    {
        var extra = Placed();
        var badge = Element(extra, "price").DeepClone().AsObject();
        badge["id"] = "badge";
        badge["text"] = "Навсегда";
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
