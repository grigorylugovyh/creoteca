using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class CreativeStagesTests
{
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    const string Model = "anthropic/claude-sonnet-5.5";

    internal static readonly SiteFacts Facts = new(
        "https://green.example.com/",
        "landing",
        "Зелёный дом",
        "ru",
        "Растения, которые не нужно спасать",
        ["Подбор растения под подоконник"],
        ["Гарантия 30 дней", "Доставка за 2 часа"],
        ["Занятые горожане"],
        "дружелюбный",
        [new SitePrice("Доставка", 490, "RUB", null)],
        null,
        ["Подобрать растение"],
        ["+7 495 000-00-00"],
        new SitePalette("#0F2A1F", "#F4F7F2", "#7BD389"),
        "image-1",
        [
            new SiteAsset("image-1", "svg", "logo", "images/1.svg", "Зелёный дом", null, null, null),
            new SiteAsset("image-2", "image", "content", "images/2.jpg", "Монстера", 1600, 1067, null),
            new SiteAsset("video-1", "video", "content", "videos/1.webm", null, 1280, 720, 6),
        ],
        "C:/snapshots/green");

    static StageRunner Runner(FakeChatClient chat) =>
        new(new LlmClient(chat, Catalog), new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}")));

    const string ValidBrief = """
        {
          "productName": "Подбор и доставка комнатных растений",
          "category": "растения",
          "valueProposition": "Растения, которые не нужно спасать",
          "offer": "Доставка за 490 ₽",
          "audience": ["Занятые горожане"],
          "pains": ["Растения погибают из-за неправильного места"],
          "benefits": ["Гарантия 30 дней", "Доставка за 2 часа"],
          "proofs": ["Гарантия 30 дней"],
          "tone": "дружелюбный",
          "cta": "Подобрать растение",
          "mustInclude": ["Гарантия 30 дней"],
          "avoid": ["Обещания, которых нет на сайте"]
        }
        """;

    static string Concepts(int count) => "{\"concepts\":[" + string.Join(",", Enumerable.Range(1, count).Select(i =>
        $$"""{"id":"concept-{{i}}","title":"Идея {{i}}","approach":"Подход {{i}}","hook":"Хук {{i}}","structure":"Хук, решение, оффер","whyItWorks":"Потому что {{i}}"}""")) + "]}";

    static string Script(string assets = "\"image-2\"", int lastDuration = 4, string firstText = "Растения погибают?") => $$"""
        {
          "conceptId": "concept-2",
          "steps": [
            { "id": "step-1", "goal": "hook", "screenText": "{{firstText}}", "visualIdea": "Грустный фикус", "assets": [], "illustration": "Поникший фикус в горшке", "duration": 3, "emotion": "сочувствие" },
            { "id": "step-2", "goal": "solution", "screenText": "Подберём растение под ваш подоконник", "visualIdea": "Фото монстеры", "assets": [{{assets}}], "illustration": null, "duration": 4, "emotion": "облегчение" },
            { "id": "step-3", "goal": "proof", "screenText": "Гарантия 30 дней", "visualIdea": "Видео оранжереи", "assets": ["video-1"], "illustration": null, "duration": 4, "emotion": "доверие" },
            { "id": "step-4", "goal": "cta", "screenText": "Подобрать растение", "visualIdea": "Логотип и кнопка", "assets": ["image-1"], "illustration": null, "duration": {{lastDuration}}, "emotion": "решимость" }
          ]
        }
        """;

    static Brief ParsedBrief => JsonReply.Parse<Brief>(ValidBrief).Value!;

    static Concept ParsedConcept => JsonReply.Parse<ConceptSet>(Concepts(3)).Value!.Concepts[1];

    [Fact]
    public void AnAddressIsNotAPhoneAndLabelsAreDropped()
    {
        var facts = Facts with { Contacts = ["Адрес: 129 626, г. Москва, проспект Мира, д. 102, стр. 31, помещение 5Н/3", "Email: hr@hd-school.ru", "Телефон: 8 (800) 500-01-96", "TELEGRAM"] };

        var contacts = BriefContacts.From(facts);

        Assert.Equal(["8 (800) 500-01-96"], contacts.Phones);
        Assert.Equal(["hr@hd-school.ru"], contacts.Emails);
    }

    [Fact]
    public async Task BriefIsBuiltFromFacts()
    {
        var chat = new FakeChatClient(ValidBrief);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("Доставка за 490 ₽", result.Value!.Offer);
        Assert.Equal("green.example.com", result.Value.Contacts!.Site);
        Assert.Equal(["+7 495 000-00-00"], result.Value.Contacts!.Phones);
        Assert.Contains("Гарантия 30 дней", chat.Calls[0].Messages[0].Text);
        Assert.IsType<Microsoft.Extensions.AI.ChatResponseFormatJson>(chat.Calls[0].Options!.ResponseFormat);
    }

    [Fact]
    public async Task BriefWithInventedNumberIsSentBack()
    {
        var chat = new FakeChatClient(ValidBrief.Replace("Доставка за 490 ₽", "Скидка 50% на первый заказ"), ValidBrief);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success);
        Assert.Contains("/offer", chat.Calls[1].Messages[2].Text);
        Assert.Contains("50", chat.Calls[1].Messages[2].Text);
    }

    internal const string BriefV2 = """
        {
          "product": { "name": "Подбор комнатных растений", "description": "Растения, которые не нужно спасать. Доставка за 2 часа." },
          "mainOffer": { "text": "Подберём растение под ваш подоконник с гарантией 30 дней", "price": null, "currency": null },
          "avatar": {
            "who": "Занятой горожанин",
            "situation": "Нет времени разбираться, какое растение выживет дома",
            "mainPain": "Растения желтеют и погибают",
            "hooks": ["Опять засохло растение?", "Листья желтеют?", "Цветы не живут у вас?"]
          },
          "callToAction": { "action": "Оставить заявку на подбор растения", "buttonText": "Подобрать растение" },
          "benefits": ["Гарантия 30 дней", "Доставка за 2 часа"],
          "facts": ["Гарантия 30 дней", "Растения, которые не нужно спасать"],
          "missing": [{ "gap": "Нет фото растений в интерьере", "recommendation": "Добавить 3–5 фото растений у клиентов" }],
          "tone": "дружелюбный",
          "avoid": ["Обещания, которых нет на сайте"]
        }
        """;

    static PromptTemplate BriefPromptV2 => Prompts.Get("brief", "default", 2);

    [Fact]
    public async Task BriefV2HasAvatarOfferCallToActionFactsAndGaps()
    {
        var chat = new FakeChatClient(BriefV2);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model, BriefPromptV2);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var brief = result.Value!;
        Assert.True(brief.IsV2);
        Assert.Equal("Растения желтеют и погибают", brief.Avatar!.MainPain);
        Assert.Equal("Подобрать растение", brief.ButtonText);
        Assert.Single(brief.Missing!);
        var schema = ((Microsoft.Extensions.AI.ChatResponseFormatJson)chat.Calls[0].Options!.ResponseFormat!).Schema!.Value.GetRawText();
        Assert.Contains("avatar", schema);
        Assert.Contains("missing", schema);
    }

    [Fact]
    public async Task BriefV2FactsMustBeVerbatim()
    {
        var chat = new FakeChatClient(BriefV2.Replace("\"facts\": [\"Гарантия 30 дней\",", "\"facts\": [\"Работаем без выходных\","), BriefV2);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model, BriefPromptV2);

        Assert.True(result.Success);
        Assert.Contains("/facts/0", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task BriefV2AcceptsFactsFromUserMaterials()
    {
        var chat = new FakeChatClient(BriefV2.Replace("\"facts\": [\"Гарантия 30 дней\",", "\"facts\": [\"Работаем без выходных\","));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts with { SourceText = "Материалы пользователя:\nРаботаем   без выходных." }, "run-ingest", Model, BriefPromptV2);

        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task BriefV2CallToActionIsSet()
    {
        var broken = BriefV2
            .Replace("\"buttonText\": \"Подобрать растение\"", "\"buttonText\": \"\"");
        var chat = new FakeChatClient(broken, BriefV2);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model, BriefPromptV2);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/callToAction/buttonText", fix);
    }

    internal const string ScriptV3 = """
        {
          "conceptId": "concept-2",
          "summary": "Зритель узнаёт засыхающее растение, видит, что подбор с гарантией решает проблему, и оставляет заявку",
          "headline": "Растения, которые не нужно спасать",
          "firstFrame": { "text": "Листья желтеют?", "visual": "Крупно растение с жёлтыми листьями", "pain": "Растения желтеют и погибают" },
          "offer": { "text": "Подберём растение под ваш подоконник с гарантией 30 дней", "price": null },
          "steps": [
            { "id": "step-1", "goal": "hook", "screenText": "Листья желтеют?", "visualIdea": "Жёлтые листья крупно", "assets": [], "illustration": "Растение с жёлтыми листьями", "duration": 2.5, "emotion": "узнавание" },
            { "id": "step-2", "goal": "pain", "screenText": "Растение снова погибает", "visualIdea": "Поникшее растение", "assets": [], "illustration": null, "duration": 2.5, "emotion": "досада" },
            { "id": "step-3", "goal": "solution", "screenText": "Подберём растение под ваш свет", "visualIdea": "Фото монстеры", "assets": ["image-2"], "illustration": null, "duration": 3, "emotion": "облегчение" },
            { "id": "step-4", "goal": "ease", "screenText": "Доставка за 2 часа", "visualIdea": "Курьер с растением", "assets": [], "illustration": null, "duration": 2, "emotion": "спокойствие" },
            { "id": "step-5", "goal": "offer", "screenText": "Гарантия 30 дней на растение", "visualIdea": "Крупная цифра 30", "assets": [], "illustration": null, "duration": 3, "emotion": "доверие" },
            { "id": "step-6", "goal": "cta", "screenText": "Зелёный дом. Подобрать растение", "visualIdea": "Логотип и кнопка", "assets": ["image-1"], "illustration": null, "duration": 2, "emotion": "решимость" }
          ],
          "whyEffective": "Первый кадр называет симптом, который аватар видит каждый день, а гарантия снимает страх снова потерять растение"
        }
        """;

    static Brief ParsedBriefV2 => JsonReply.Parse<Brief>(BriefV2).Value!;

    static PromptTemplate ScriptPromptV3 => Prompts.Get("script", "default", 3);

    [Fact]
    public async Task ScriptV3HasSummaryFirstFrameOfferPlanAndReasoning()
    {
        var chat = new FakeChatClient(ScriptV3);

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBriefV2, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var script = result.Value!;
        Assert.Equal("Листья желтеют?", script.FirstFrame!.Text);
        Assert.Equal("ease", script.Steps[3].Goal);
        Assert.NotNull(script.WhyEffective);
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Листья желтеют?", prompt);
        Assert.Contains("Подобрать растение", prompt);
    }

    [Fact]
    public async Task ScriptEndsWithButtonText()
    {
        var broken = ScriptV3
            .Replace("\"Зелёный дом. Подобрать растение\"", "\"Звоните нам\"");
        var chat = new FakeChatClient(broken, ScriptV3);
        var brief = ParsedBriefV2 with { CallToAction = ParsedBriefV2.CallToAction! with { Required = true } };

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, brief, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/steps/5/screenText", fix);
    }

    [Fact]
    public async Task ScriptMayEndWithOfferWhenCallToActionIsOptional()
    {
        var script = System.Text.Json.Nodes.JsonNode.Parse(ScriptV3)!.AsObject();
        var steps = script["steps"]!.AsArray();
        steps.RemoveAt(steps.Count - 1);
        var chat = new FakeChatClient(script.ToJsonString());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBriefV2, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    static Brief LeadBrief => ParsedBriefV2 with { Lead = new("Растение приживётся, или заменим", "Гарантия 30 дней", "aware") };

    internal const string HookReadings = """
        { "readings": [
          { "hook": "Опять засохло растение?", "about": "растения засыхают", "audience": "у кого дома растения", "offer": "помощь с растениями" },
          { "hook": "Листья желтеют?", "about": "листья желтеют", "audience": "владельцы растений", "offer": "непонятно" },
          { "hook": "Цветы не живут у вас?", "about": "цветы гибнут", "audience": "владельцы цветов", "offer": "подбор растений" } ] }
        """;

    internal static string HookVerdicts(params bool[] understood) => "{ \"verdicts\": [" + string.Join(",", new[] { "Опять засохло растение?", "Листья желтеют?", "Цветы не живут у вас?" }.Select((hook, i) =>
        $$"""{ "hook": "{{hook}}", "understood": {{((understood.Length == 0 || understood[i]) ? "true" : "false")}}, "reason": "{{((understood.Length == 0 || understood[i]) ? "" : "непонятно, что предлагают")}}" }""")) + "] }";

    internal static string LeadBriefJson => BriefV2.Replace("\"tone\":", "\"lead\": { \"benefit\": \"Растение приживётся, или заменим\", \"proof\": \"Гарантия 30 дней\", \"awareness\": \"aware\" }, \"tone\":");

    static string RankedBrief(string proof, string firstFact = "Растения, которые не нужно спасать") => BriefV2.Replace("\"tone\":",
        "\"lead\": { \"benefit\": \"Растение приживётся, или заменим\", \"proof\": \"" + proof + "\", \"awareness\": \"aware\" }, " +
        "\"strengths\": [ { \"fact\": \"Гарантия 30 дней\", \"level\": 3 }, { \"fact\": \"" + firstFact + "\", \"level\": 1 } ], \"tone\":");

    static string ArguedBrief(string arguments) => BriefV2.Replace("\"tone\":", "\"arguments\": " + arguments + ", \"tone\":");

    const string GoodArguments = """
        [ { "line": "Доставка за 2 часа", "source": "Доставка за 2 часа", "kind": "ease", "level": 2 },
          { "line": "Гарантия 30 дней", "source": "Гарантия 30 дней", "kind": "trust", "level": 3 },
          { "line": "Подберём растение под подоконник", "source": "Подбор растения под подоконник", "kind": "result", "level": 1 } ]
        """;

    [Fact]
    public async Task BriefArgumentsAreOneThoughtEachShortBackedAndNumbered()
    {
        var broken = ArguedBrief("""
            [ { "line": "Гарантия 30 дней", "source": "Гарантия 30 дней", "kind": "trust", "level": 3 },
              { "line": "Доставим любое растение к вам домой всего за 2 часа", "source": "Доставка за 2 часа", "kind": "ease", "level": 2 },
              { "line": "Привезём за час", "source": "Привезём за час", "kind": "magic", "level": 2 },
              { "line": "Гарантия 30 дней!", "source": "Гарантия 30 дней", "kind": "trust", "level": 4 } ]
            """);
        var chat = new FakeChatClient(broken, ArguedBrief(GoodArguments));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("how — как это работает", chat.Calls[0].Messages[0].Text);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/arguments/1/line", fix);
        Assert.Contains("/arguments/2/source", fix);
        Assert.Contains("/arguments/2/kind", fix);
        Assert.Contains("/arguments/3/line", fix);
        Assert.Contains("/arguments/3/level", fix);
        Assert.DoesNotContain("/arguments/0", fix);
        Assert.Equal(["arg-1", "arg-2", "arg-3"], result.Value!.Arguments!.Select(a => a.Id));
    }

    [Fact]
    public async Task OfferHasAShortScreenLineThatRepeatsNoArgument()
    {
        var offer = "\"mainOffer\": { \"text\": \"Подберём растение под ваш подоконник с гарантией 30 дней\", \"price\": null, \"currency\": null";
        var broken = ArguedBrief(GoodArguments).Replace(offer, offer + ", \"line\": \"Гарантия 30 дней\"");
        var tooLong = ArguedBrief(GoodArguments).Replace(offer, offer + ", \"line\": \"Подберём растение под ваш подоконник с гарантией на целых 30 дней\"");
        var good = ArguedBrief(GoodArguments).Replace(offer, offer + ", \"line\": \"Подбор растения под подоконник\"");
        var chat = new FakeChatClient(broken, tooLong, good);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/mainOffer/line", chat.Calls[1].Messages[2].Text);
        Assert.Contains("repeats", chat.Calls[1].Messages[2].Text);
        Assert.Contains("/mainOffer/line", chat.Calls[2].Messages[4].Text);
        Assert.Equal("Подбор растения под подоконник", result.Value!.MainOffer!.Line);
        Assert.Equal("Подбор растения под подоконник", Timeline.Build(result.Value, AdFormats.Default[0]).Slots[^1].Line);
    }

    [Fact]
    public async Task RankedFactsAreVerbatimAndLevelled()
    {
        var broken = RankedBrief("Растения, которые не нужно спасать", "Растения живут вечно").Replace("\"level\": 3", "\"level\": 5");
        var chat = new FakeChatClient(broken, HookReadings, HookVerdicts(), BriefClaims(), RankedBrief("Растения, которые не нужно спасать"), HookReadings, HookVerdicts(), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[4].Messages[2].Text!;
        Assert.Contains("/strengths/0/level", fix);
        Assert.Contains("/strengths/1/fact", fix);
    }

    static string TrialBrief(string terms) => BriefV2.Replace(
        "\"mainOffer\": { \"text\": \"Подберём растение под ваш подоконник с гарантией 30 дней\", \"price\": null, \"currency\": null }",
        "\"mainOffer\": { \"text\": \"Подбор растения за 1 ₽\", \"price\": 1, \"currency\": \"RUB\", \"terms\": " + terms + " }");

    [Fact]
    public async Task PriceWithConditionsNeedsItsTermsInTheOffer()
    {
        var facts = Facts with
        {
            Offers = ["1 руб. первые 3 дня, далее 800 рублей каждые 7 дней"],
            Prices = [new SitePrice("Пробный доступ первые 3 дня", 1, "RUB", null), new SitePrice("Доставка", 490, "RUB", null)],
        };
        var chat = new FakeChatClient(TrialBrief("null"), TrialBrief("\"1 руб. первые 3 дня, далее 800 рублей каждые 7 дней\""));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/mainOffer/terms", chat.Calls[1].Messages[2].Text);
        Assert.Equal("1 руб. первые 3 дня, далее 800 рублей каждые 7 дней", result.Value!.MainOffer!.Terms);
    }

    [Fact]
    public async Task PlainPriceNeedsNoTerms()
    {
        var chat = new FakeChatClient(TrialBrief("null"));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts with { Prices = [new SitePrice("Подбор", 1, "RUB", null)] }, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    static SiteFacts SegmentFacts => Facts with
    {
        Segments = [new("segment-1", "Владельцы офисов", "Растения в офисе засыхают", "Гарантия 30 дней", 3), new("segment-2", "Новосёлы", "Пустой подоконник в новой квартире", "Доставка за 2 часа", 2)],
    };

    [Fact]
    public async Task BriefIsWrittenForTheRecommendedSegmentByDefault()
    {
        var chat = new FakeChatClient(BriefV2);

        await new BriefStage(Runner(chat), Prompts).RunAsync(SegmentFacts, "run-ingest", Model);

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Новосёлы", prompt);
        Assert.DoesNotContain("Владельцы офисов", prompt);
    }

    [Fact]
    public async Task EqualSegmentsArePickedByConcreteProofThenLowerEntryPrice()
    {
        var facts = Facts with
        {
            Segments =
            [
                new("segment-1", "Компании", "Нужен подрядчик", "Ухаживаем за растениями", 1, 4000),
                new("segment-2", "Дома", "Растение болеет", "Разберём причину за 1 визит", 1, 1000),
                new("segment-3", "Магазин", "Ищу горшок", "Привезём за 2 часа", 1, 500),
            ],
        };

        Assert.Equal("segment-3", BriefStage.Segment(facts, null)!.Id);
        Assert.Equal("segment-2", BriefStage.Segment(facts with { Segments = [.. facts.Segments!.Take(2)] }, null)!.Id);
        Assert.Equal("segment-1", BriefStage.Segment(facts, "segment-1")!.Id);
    }

    [Fact]
    public void PrimarySegmentIsRecommendedOverAStrongerProof()
    {
        var facts = Facts with
        {
            Segments =
            [
                new("segment-1", "Художники уровня middle", "Хочу выйти на коммерческий уровень", "Первый гонорар за 3 месяца", 1),
                new("segment-2", "Начинающие", "Хочу рисовать, но не знаю, с чего начать", "Учитесь у художников-практиков", 3, Primary: true),
            ],
        };

        Assert.Equal("segment-2", BriefStage.Segment(facts, null)!.Id);
        Assert.Equal("segment-1", BriefStage.Segment(facts, "segment-1")!.Id);
    }

    [Fact]
    public async Task BriefIsWrittenForTheChosenSegment()
    {
        var chat = new FakeChatClient(BriefV2);

        await new BriefStage(Runner(chat), Prompts).RunAsync(SegmentFacts, "run-ingest", Model, segment: "segment-1");

        Assert.Contains("Владельцы офисов", chat.Calls[0].Messages[0].Text);
    }

    internal static string BriefClaims(int hooks = 3, string? unsupported = null) => "{ \"claims\": [" + string.Join(",",
        new[] { "offer" }.Concat(Enumerable.Range(1, hooks).Select(i => $"hook-{i}")).Concat(["benefit-1", "benefit-2"]).Select(id =>
            $$"""{ "stepId": "{{id}}", "supported": {{(id == unsupported ? "false" : "true")}}, "reason": "{{(id == unsupported ? "на сайте не сказано, что подбирают под подоконник" : "")}}" }""")) + "] }";

    [Fact]
    public async Task BriefOfferHooksAndBenefitsMustBeBackedBySite()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims(unsupported: "offer"), LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("- offer: Подберём растение под ваш подоконник с гарантией 30 дней", chat.Calls[3].Messages[0].Text);
        Assert.DoesNotContain("- benefit-2", chat.Calls[3].Messages[0].Text);
        var fix = chat.Calls[4].Messages[2].Text!;
        Assert.Contains("/mainOffer/text: \"Подберём растение под ваш подоконник с гарантией 30 дней\"", fix);
        Assert.Contains("на сайте не сказано, что подбирают под подоконник", fix);
    }

    [Theory]
    [InlineData("АКЦИЯ!!! Скидка 10% действует в филиале по ул. Армавирская, 20 с 1 июля и до конца 2024 года на шиномонтаж", "до конца 2024")]
    [InlineData("Скидка 10% на шиномонтаж до 31.12.2025", "до 31.12.2025")]
    [InlineData("Скидка 10% на шиномонтаж по 30 июня 2025 года", "по 30 июня 2025")]
    [InlineData("Скидка 10% на шиномонтаж до конца 2026 года", null)]
    [InlineData("Скидка 10% на шиномонтаж. Филиал работает с декабря 2024 года", null)]
    [InlineData("Скидка 15% до конца 2024 года. Скидка 10% на шиномонтаж всегда", null)]
    public void OfferThatTheSiteSaysHasEndedIsANote(string site, string? ended)
    {
        var brief = ParsedBriefV2 with { MainOffer = new("Скидка 10% на услуги шиномонтажа", null, null, null, "Скидка 10% на шиномонтаж") };

        var notes = BriefStage.Ended(brief, site, 2026);

        if (ended is null)
            Assert.Empty(notes);
        else
            Assert.Contains(ended, Assert.Single(notes));
    }

    [Fact]
    public async Task HookTheSiteDoesNotBackIsDroppedWhenTwoRemain()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims(unsupported: "hook-2"));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(4, chat.Calls.Count);
        Assert.Equal(["Опять засохло растение?", "Цветы не живут у вас?"], result.Value!.Avatar!.Hooks);
    }

    [Fact]
    public async Task PriceFromThePageMarkupIsASiteFact()
    {
        var chat = new FakeChatClient(BriefV2.Replace("\"facts\": [\"Гарантия 30 дней\",", "\"facts\": [\"Стоимость обучения: 49 500 ₽\","));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts with { Prices = [new SitePrice("Стоимость обучения", 49500, "RUB", null)] }, "run-ingest", Model, BriefPromptV2);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task EndedOfferDoesNotStopTheBrief()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts with { SourceText = "Гарантия 30 дней действует до конца 2024 года." }, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(4, chat.Calls.Count);
        Assert.Contains(result.Warnings ?? [], w => w.Contains("до конца 2024"));
    }

    [Fact]
    public async Task EveryBriefCheckSpeaksInTheSameAttempt()
    {
        var broken = LeadBriefJson.Replace("\"facts\": [\"Гарантия 30 дней\",", "\"facts\": [\"Работаем без выходных\",");
        var chat = new FakeChatClient(broken, HookReadings, HookVerdicts(false, false, true), BriefClaims(1, "offer"), LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[4].Messages[2].Text!;
        Assert.Contains("/facts/0", fix);
        Assert.Contains("/avatar/hooks/0", fix);
        Assert.Contains("/mainOffer/text", fix);
    }

    [Fact]
    public async Task ClaimJudgeRunsOnItsOwnModel()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims());

        await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model, judgeModel: "z-ai/glm-5.3");

        Assert.Equal(Model, chat.Calls[2].Options!.ModelId);
        Assert.Equal("z-ai/glm-5.3", chat.Calls[3].Options!.ModelId);
    }

    [Fact]
    public async Task MisreadHooksAreDroppedWhenTwoRemain()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(true, false, true), BriefClaims(2));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(4, chat.Calls.Count);
        Assert.Equal(["Опять засохло растение?", "Цветы не живут у вас?"], result.Value!.Avatar!.Hooks);
        var blind = chat.Calls[1].Messages[0].Text!;
        Assert.Contains("Листья желтеют?", blind);
        Assert.DoesNotContain("Растения, которые не нужно спасать", blind);
        Assert.Contains("Растение приживётся, или заменим", chat.Calls[2].Messages[0].Text);
    }

    [Fact]
    public async Task HookWhosePromiseDoesNotAnswerItsSituationIsDropped()
    {
        var verdicts = HookVerdicts().Replace("""{ "hook": "Листья желтеют?", "understood": true, "reason": "" }""", """{ "hook": "Листья желтеют?", "understood": true, "answers": false, "reason": "подарок не помогает с жёлтыми листьями" }""");
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, verdicts, BriefClaims(2));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(["Опять засохло растение?", "Цветы не живут у вас?"], result.Value!.Avatar!.Hooks);
        Assert.Contains("answers", chat.Calls[2].Messages[0].Text);
    }

    static string ProductBrief(params string[] hooks) => LeadBriefJson
        .Replace("\"hooks\": [\"Опять засохло растение?\", \"Листья желтеют?\", \"Цветы не живут у вас?\"]", "\"hooks\": [" + string.Join(", ", hooks.Select(h => $"\"{h}\"")) + "], \"hookStyle\": \"product\"");

    [Fact]
    public async Task ProductHooksAreNotCheckedForASituation()
    {
        var verdicts = HookVerdicts().Replace("\"understood\": true,", "\"understood\": true, \"answers\": false,");
        var chat = new FakeChatClient(ProductBrief("Опять засохло растение?", "Листья желтеют?", "Цветы не живут у вас?").Replace("?", ""), HookReadings.Replace("?", ""), verdicts.Replace("?", ""), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("product", result.Value!.Avatar!.HookStyle);
        Assert.Equal(3, result.Value.Avatar.Hooks.Count);
        Assert.Contains("product", chat.Calls[2].Messages[0].Text);
    }

    [Fact]
    public async Task BriefIsSentBackWhenFewerThanTwoHooksAreUnderstood()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(true, false, false), BriefClaims(1), LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(8, chat.Calls.Count);
        var fix = chat.Calls[4].Messages[2].Text!;
        Assert.Contains("/avatar/hooks/1", fix);
        Assert.Contains("непонятно, что предлагают", fix);
    }

    [Fact]
    public async Task BriefWithoutHooksIsSentBack()
    {
        var hookless = System.Text.RegularExpressions.Regex.Replace(LeadBriefJson, @",\s*""hooks"": \[[^\]]*\]", "");
        var chat = new FakeChatClient(hookless, LeadBriefJson, HookReadings, HookVerdicts(), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/avatar/hooks: give 2..5 hooks, got 0", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task BriefLeadNeedsVerbatimProofAndKnownAwareness()
    {
        var good = BriefV2.Replace("\"tone\":", "\"lead\": { \"benefit\": \"Растение приживётся, или заменим\", \"proof\": \"Гарантия 30 дней\", \"awareness\": \"aware\" }, \"tone\":");
        var broken = good.Replace("\"proof\": \"Гарантия 30 дней\"", "\"proof\": \"Живут вечно\"").Replace("\"awareness\": \"aware\"", "\"awareness\": \"maybe\"");
        var chat = new FakeChatClient(broken, HookReadings, HookVerdicts(), BriefClaims(), good, HookReadings, HookVerdicts(), BriefClaims());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("Гарантия 30 дней", result.Value!.Lead!.Proof);
        var fix = chat.Calls[4].Messages[2].Text!;
        Assert.Contains("/lead/proof", fix);
        Assert.Contains("/lead/awareness", fix);
    }

    static string Claims(string? unsupported = null) => "{ \"claims\": [" + string.Join(",", Enumerable.Range(1, 6).Select(i =>
        $$"""{ "stepId": "step-{{i}}", "supported": {{($"step-{i}" == unsupported ? "false" : "true")}}, "reason": "{{($"step-{i}" == unsupported ? "на сайте нет обещания доставки за 2 часа" : "")}}" }""")) + "] }";

    [Fact]
    public async Task ScriptClaimsMustBeSupportedBySite()
    {
        var early = ScriptV3.Replace("\"goal\": \"solution\"", "\"goal\": \"benefit\"").Replace("\"screenText\": \"Растение снова погибает\"", "\"screenText\": \"Гарантия 30 дней на растение\"");
        var chat = new FakeChatClient(early, Claims("step-4"), early, Claims());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, LeadBrief, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(4, chat.Calls.Count);
        Assert.Contains("Доставка за 2 часа", chat.Calls[1].Messages[0].Text);
        var fix = chat.Calls[2].Messages[2].Text!;
        Assert.Contains("/steps/3/screenText", fix);
        Assert.Contains("на сайте нет обещания доставки за 2 часа", fix);
    }

    [Fact]
    public async Task OfferStepShowsEveryNumberOfTheOfferTerms()
    {
        var brief = ParsedBriefV2 with { MainOffer = new("Подбор за 490 ₽", 490, "RUB", "первые 30 дней, далее 490 ₽") };
        var fixedScript = ScriptV3.Replace("\"screenText\": \"Гарантия 30 дней на растение\"", "\"screenText\": \"Гарантия 30 дней, далее 490 ₽\"");
        var chat = new FakeChatClient(ScriptV3, fixedScript);

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, brief, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/steps/4/screenText", fix);
        Assert.Contains("490", fix);
    }

    [Fact]
    public async Task OfferTermsMayContinueInTheNextStep()
    {
        var brief = ParsedBriefV2 with { MainOffer = new("Подбор за 490 ₽", 490, "RUB", "первые 30 дней, далее 490 ₽") };
        var split = ScriptV3.Replace("\"screenText\": \"Зелёный дом. Подобрать растение\"", "\"screenText\": \"Далее 490 ₽\"");
        var chat = new FakeChatClient(split);

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, brief, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.DoesNotContain(result.Errors.Concat(result.Warnings ?? []), e => e.Contains("price conditions"));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task ConceptsNeedExactlyThree()
    {
        var chat = new FakeChatClient(Concepts(2), Concepts(3));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, "run-brief", Model);

        Assert.True(result.Success);
        Assert.Equal(3, result.Value!.Concepts.Count);
        Assert.Contains("/concepts", chat.Calls[1].Messages[2].Text);
    }

    const string ConceptLines = """[{"text":"Растения погибают?","short":true},{"text":"Подберём растение под ваш подоконник","short":true},{"text":"Доставка за 2 часа","short":false},{"text":"Гарантия 30 дней","short":true},{"text":"Подобрать растение","short":true}]""";

    const string ConceptHero = """{"object":"лист фикуса","states":["зелёный","жёлтый","снова зелёный"]}""";

    static string LinedConcepts(string lines = ConceptLines, string hero = ConceptHero) =>
        Concepts(3).Replace("\"whyItWorks\":\"Потому что 1\"", "\"whyItWorks\":\"Потому что 1\",\"lines\":" + lines + ",\"hero\":" + hero);

    [Theory]
    [InlineData(15, true)]
    [InlineData(30, false)]
    public async Task ScriptShowsTheConceptLinesForItsDuration(int duration, bool fits)
    {
        var concept = JsonReply.Parse<ConceptSet>(LinedConcepts()).Value!.Concepts[0] with { Id = "concept-2" };
        var chat = new FakeChatClient(Script(lastDuration: duration - 11), Script(lastDuration: duration - 11), Script(lastDuration: duration - 11));

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, concept, duration, "run-concepts", Model);

        Assert.Equal(fits, chat.Calls.Count == 1);
        if (!fits)
            Assert.Contains("Доставка за 2 часа", chat.Calls[1].Messages[2].Text);
    }

    const string ShortLines = """[{"text":"Растения погибают?","short":true},{"text":"Подберём растение под ваш подоконник","short":true},{"text":"Гарантия 30 дней","short":true},{"text":"Подобрать растение","short":true}]""";

    static Brief TimelineBrief => ParsedBriefV2 with
    {
        MainOffer = new("Подберём растение под ваш подоконник", null, null, Line: "Подбор растения под подоконник"),
        Avatar = ParsedBriefV2.Avatar! with { HookStyle = "product" },
        Arguments = [.. new (string Line, string Kind, int Level)[]
        {
            ("Растение приживётся за 2 недели", "result", 1), ("Подбор под ваш свет", "result", 1), ("Растения без ухода", "result", 1),
            ("Доставка за 2 часа", "ease", 2), ("Пересадка за 30 минут", "ease", 2), ("Гарантия 30 дней", "trust", 3), ("500 клиентов", "trust", 3),
            ("Смотрим свет и полив", "how", 2), ("Подбираем горшок", "how", 2), ("50 видов растений", "product", 2), ("Горшок в комплекте", "product", 2),
        }.Select((a, i) => new BriefArgument(a.Line, a.Line, a.Kind, a.Level, $"arg-{i + 1}"))],
    };

    static string TimelineConcepts(params (string Format, int Drop)[] ideas) => "{\"concepts\":[" + string.Join(",", ideas.Select((idea, i) =>
    {
        var format = AdFormats.Default.Single(f => f.Id == idea.Format);
        var timeline = Timeline.Build(TimelineBrief, format);
        var count = timeline.Unfit is null ? Timeline.Numbered(timeline).Count : 3;
        var visuals = string.Join(",", Enumerable.Range(1, count - idea.Drop).Select(n => $$"""{"n":{{n}},"visual":"кадр {{n}}"}"""));
        return $$"""{"id":"concept-{{i + 1}}","title":"Идея {{i + 1}}","approach":"Подход","whyItWorks":"Потому что","format":"{{idea.Format}}","hero":{"object":"лист фикуса","states":["жёлтый","зелёный"]},"hooks":[{"text":"Гарантия 30 дней","style":"product","scene":"лист зеленеет"},{"text":"Доставка за 2 часа","style":"product","scene":"горшок въезжает"},{"text":"Подбор растения под подоконник","style":"product","scene":"подоконник светлеет"}],"visuals":[{{visuals}}]}""";
    })) + "]}";

    [Fact]
    public void ScriptIsBuiltByCodeFromTheTimelineAndTheIdea()
    {
        var concept = JsonReply.Parse<ConceptSet>(TimelineConcepts(("three-reasons", 0))).Value!.Concepts[0];
        var timeline = Timeline.Build(TimelineBrief, AdFormats.Default.Single(f => f.Id == "three-reasons"));

        var (script, lined) = ScriptStage.FromTimeline(TimelineBrief, concept, timeline, hook: 2);

        var slots = Timeline.Numbered(timeline);
        Assert.Equal(slots.Count, script.Steps.Count);
        Assert.Equal("Подбор растения под подоконник", script.Steps[0].ScreenText);
        Assert.Equal("hook", script.Steps[0].Goal);
        Assert.Contains("кадр 1", script.Steps[0].VisualIdea);
        Assert.Contains("подоконник светлеет", script.Steps[0].VisualIdea);
        Assert.Equal(slots[1].Line, script.Steps[1].ScreenText);
        Assert.Equal("кадр 2", script.Steps[1].VisualIdea);
        Assert.Equal("Подбор растения под подоконник", script.Steps[^1].ScreenText);
        Assert.Equal("offer", script.Steps[^1].Goal);
        Assert.Equal(slots.Where(s => !s.Slot.Only30).Count(), lined.Lines!.Count(l => l.Short));
        Assert.Equal(slots.Select((s, i) => (s, i)).Where(x => !x.s.Slot.Only30).Select(x => script.Steps[x.i].Id).ToHashSet(), SceneDirectionStage.ShortSteps(lined, script));
    }

    [Fact]
    public void ScriptDropsTheArgumentThatTheChosenHookAlreadySays()
    {
        var concept = JsonReply.Parse<ConceptSet>(TimelineConcepts(("three-reasons", 0))).Value!.Concepts[0];
        concept = concept with { Hooks = [.. concept.Hooks!.Take(2), new HookScene("Доставка растений за 2 часа", "product", "горшок въезжает")] };
        var timeline = Timeline.Build(TimelineBrief, AdFormats.Default.Single(f => f.Id == "three-reasons"));
        Assert.Contains(Timeline.Numbered(timeline), s => s.Line == "Доставка за 2 часа");

        var (script, _) = ScriptStage.FromTimeline(TimelineBrief, concept, timeline, hook: 2);

        Assert.Equal("Доставка растений за 2 часа", script.Steps[0].ScreenText);
        Assert.DoesNotContain(script.Steps.Skip(1), s => s.ScreenText == "Доставка за 2 часа");
        var kept = Timeline.Numbered(timeline).Select(s => s.Line).ToHashSet();
        Assert.All(script.Steps.Skip(1).Where(s => kept.Contains(s.ScreenText)), s => Assert.StartsWith("кадр", s.VisualIdea));
        Assert.Contains(script.Steps.Skip(1), s => !kept.Contains(s.ScreenText) && !s.VisualIdea.StartsWith("кадр"));
    }

    static Brief HookedTimelineBrief => TimelineBrief with { Avatar = TimelineBrief.Avatar! with { Hooks = ["Подбор растения под подоконник", "Гарантия 30 дней", "Доставка за 2 часа"] } };

    [Fact]
    public async Task ConceptHooksAreTheBriefHooksAndAreNotJudgedAgain()
    {
        var wrong = TimelineConcepts(("before-after", 0), ("three-reasons", 0), ("demo", 0));
        var first = wrong.IndexOf("\"Доставка за 2 часа\"");
        wrong = wrong[..first] + "\"Растения за 2 часа\"" + wrong[(first + "\"Доставка за 2 часа\"".Length)..];
        var second = wrong.IndexOf("\"Подбор растения под подоконник\"", wrong.IndexOf("concept-2"));
        wrong = wrong[..second] + "\"Гарантия 30 дней\"" + wrong[(second + "\"Подбор растения под подоконник\"".Length)..];
        var chat = new FakeChatClient(wrong, TimelineConcepts(("before-after", 0), ("three-reasons", 0), ("demo", 0)));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, HookedTimelineBrief, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/concepts/0/hooks/1/text: \"Растения за 2 часа\"", fix);
        Assert.Contains("/concepts/1/hooks/2/text: \"Гарантия 30 дней\"", fix);
        Assert.DoesNotContain("/concepts/2", fix);
    }

    [Fact]
    public async Task ConceptTakesAsManyHooksAsTheBriefKept()
    {
        var two = HookedTimelineBrief with { Avatar = HookedTimelineBrief.Avatar! with { Hooks = ["Подбор растения под подоконник", "Гарантия 30 дней"] } };
        var three = TimelineConcepts(("before-after", 0), ("three-reasons", 0), ("demo", 0)).Replace(",{\"text\":\"Доставка за 2 часа\",\"style\":\"product\",\"scene\":\"горшок въезжает\"}", ",{\"text\":\"Гарантия 30 дней\",\"style\":\"product\",\"scene\":\"горшок въезжает\"}");
        var chat = new FakeChatClient(three, TimelineConcepts(("before-after", 0), ("three-reasons", 0), ("demo", 0)).Replace(",{\"text\":\"Доставка за 2 часа\",\"style\":\"product\",\"scene\":\"горшок въезжает\"}", ""));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, two, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/concepts/0/hooks: give 2 hook scenes with different hooks of the brief, got 3", chat.Calls[1].Messages[2].Text);
        Assert.Equal(2, result.Value!.Concepts[0].Hooks!.Count);
    }

    [Fact]
    public void BriefKeepsTheWorkBehindItsHooks()
    {
        var json = BriefV2.Replace("\"hooks\": [", """
            "hookWork": {
              "sells": "Мы продаём комнатные растения для занятых горожан, чтобы дома было зелено без ухода",
              "moment": "растение опять засохло",
              "result": "живое растение без хлопот",
              "barrier": "боится, что снова погибнет",
              "facts": [{ "fact": "Гарантия 30 дней", "meaning": "если погибнет, заменят" }],
              "drafts": [{ "angle": "barrier", "text": "Комнатные растения с гарантией 30 дней", "stranger": "растения; мне, если цветы гибнут; гарантия" }],
              "choice": "гарантия снимает главный страх"
            },
            "hooks": [
            """);

        var brief = JsonReply.Parse<Brief>(json).Value!;

        Assert.StartsWith("Мы продаём комнатные растения", brief.Avatar!.HookWork!.Sells);
        Assert.Equal("barrier", brief.Avatar.HookWork.Drafts[0].Angle);
        Assert.Equal("если погибнет, заменят", brief.Avatar.HookWork.Facts[0].Meaning);
        var avatar = Schemas.Load("brief-v10").GetProperty("properties").GetProperty("avatar");
        Assert.Contains("hookWork", avatar.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("brief-v10", Prompts.Latest("brief", "default").SchemaOr("brief"));
    }

    [Fact]
    public async Task ConceptsBuildIdeasOverTheTimelinesOfFormatsThatFit()
    {
        var chat = new FakeChatClient(
            TimelineConcepts(("price-reveal", 0), ("three-reasons", 1), ("demo", 0)),
            TimelineConcepts(("before-after", 0), ("three-reasons", 0), ("demo", 0)));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, HookedTimelineBrief, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("### three-reasons", prompt);
        Assert.Contains("price-reveal: не подходит — у оффера нет цены", prompt);
        Assert.Contains("2. «", prompt);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/concepts/0/format", fix);
        Assert.Contains("/concepts/1/visuals", fix);
        Assert.DoesNotContain("/concepts/2", fix);
        Assert.Equal("before-after", result.Value!.Concepts[0].Format);
    }

    [Fact]
    public async Task ConceptLinesCheckedAtConceptsAreNotJudgedAgainInTheScript()
    {
        var concept = JsonReply.Parse<ConceptSet>(LinedConcepts()).Value!.Concepts[0] with { Id = "concept-2" };
        var chat = new FakeChatClient(Script(lastDuration: 4));

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, LeadBrief, concept, 15, "run-concepts", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    const string HookScenes = """[{"text":"Растения погибают?","style":"situation","scene":"Лист желтеет на глазах"},{"text":"Фикус за 2 часа","style":"product","scene":"Горшок въезжает на подоконник"},{"text":"Гарантия 30 дней","style":"product","scene":"Календарь листается"}]""";

    static string FormattedConcepts(string format = "problem-solution", string hooks = HookScenes) =>
        LinedConcepts().Replace("\"whyItWorks\":\"Потому что 1\"", $"\"whyItWorks\":\"Потому что 1\",\"format\":\"{format}\",\"hooks\":{hooks}");

    [Fact]
    public async Task ConceptPicksAFormatFromTheLibraryWithThreeHookScenes()
    {
        var oneHook = HookScenes[..(HookScenes.IndexOf("},{") + 1)] + "]";
        var chat = new FakeChatClient(FormattedConcepts("slideshow", oneHook), FormattedConcepts(), ConceptClaims());

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("### before-after", chat.Calls[0].Messages[0].Text);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/concepts/0/format", fix);
        Assert.Contains("/concepts/0/hooks", fix);
        var concept = result.Value!.Concepts[0];
        Assert.Equal("problem-solution", concept.Format);
        Assert.Equal("Лист желтеет на глазах", concept.Hooks![0].Scene);
    }

    [Fact]
    public async Task ConceptWithoutScreenLinesOrHeroIsSentBack()
    {
        var empty = LinedConcepts("[]", """{"object":"","states":[]}""").Replace("\"whyItWorks\":\"Потому что 1\"", "\"whyItWorks\":\"Потому что 1\",\"format\":\"problem-solution\",\"hooks\":" + HookScenes);
        var chat = new FakeChatClient(empty, FormattedConcepts(), ConceptClaims());

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/concepts/0/lines: give 4–9 screen lines, got 0", fix);
        Assert.Contains("/concepts/0/hero", fix);
    }

    static string ConceptClaims(string? unsupported = null) => "{ \"claims\": [" + string.Join(",",
        Enumerable.Range(1, 5).Select(i => $"concept-1/line-{i}").Concat(Enumerable.Range(1, 3).Select(i => $"concept-1/hook-{i}")).Select(id =>
            $$"""{ "stepId": "{{id}}", "supported": {{(id == unsupported ? "false" : "true")}}, "reason": "{{(id == unsupported ? "на сайте нет обещания доставки за 2 часа" : "")}}" }""")) + "] }";

    [Fact]
    public async Task ConceptLinesAndHooksMustBeBackedBySite()
    {
        var chat = new FakeChatClient(FormattedConcepts(), ConceptClaims("concept-1/line-3"), FormattedConcepts(), ConceptClaims());

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("- concept-1/hook-2: Фикус за 2 часа", chat.Calls[1].Messages[0].Text);
        var fix = chat.Calls[2].Messages[2].Text!;
        Assert.Contains("/concepts/0/lines/2: \"Доставка за 2 часа\"", fix);
        Assert.Contains("на сайте нет обещания доставки за 2 часа", fix);
    }

    [Fact]
    public async Task ScriptGetsTheFormatSkeletonAndTheHookScene()
    {
        var concept = JsonReply.Parse<ConceptSet>(FormattedConcepts()).Value!.Concepts[0] with { Id = "concept-2" };
        var chat = new FakeChatClient(Script(lastDuration: 4));

        await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, concept, 15, "run-concepts", Model);

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("### problem-solution", prompt);
        Assert.DoesNotContain("### before-after", prompt);
        Assert.Contains("Лист желтеет на глазах", prompt);
    }

    [Fact]
    public async Task EmptyConceptTitlesAreReportedAsEmpty()
    {
        var chat = new FakeChatClient(Concepts(3).Replace("\"Идея 1\"", "\"\"").Replace("\"Идея 2\"", "\"\""), Concepts(3));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, "run-brief", Model);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/concepts/0/title: must not be empty", fix);
        Assert.Contains("/concepts/1/title: must not be empty", fix);
        Assert.DoesNotContain("repeats", fix);
    }

    [Fact]
    public async Task ScriptFollowsConceptAndUsesKnownAssets()
    {
        var chat = new FakeChatClient(Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 15, "run-concepts", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var script = result.Value!;
        Assert.Equal(4, script.Steps.Count);
        Assert.Equal("Поникший фикус в горшке", script.Steps[0].Illustration);
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Идея 2", prompt);
        Assert.Contains("video-1", prompt);
        Assert.Contains("15", prompt);
    }

    [Fact]
    public async Task UserWishesReachTheScriptPrompt()
    {
        var chat = new FakeChatClient(Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 15, "run-concepts", Model, wishes: "меню сменяется: рамен, роллы, нигири");

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("меню сменяется: рамен, роллы, нигири", chat.Calls[0].Messages[0].Text);
    }

    [Fact]
    public async Task ScriptWithUnknownAssetIsSentBack()
    {
        var chat = new FakeChatClient(Script("\"image-9\""), Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 15, "run-concepts", Model);

        Assert.True(result.Success);
        Assert.Contains("/steps/1/assets/0", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task ScriptDurationMustFitTarget()
    {
        var chat = new FakeChatClient(Script(lastDuration: 20), Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 15, "run-concepts", Model);

        Assert.True(result.Success);
        Assert.Contains("/steps", chat.Calls[1].Messages[2].Text);
        Assert.Contains("31", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task ScriptScreenTextMustBeShortAndFactual()
    {
        var chat = new FakeChatClient(Script(firstText: "Уже 12000 довольных клиентов и ещё немного текста, чтобы строка точно вышла за предел в девяносто символов"), Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 15, "run-concepts", Model);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/steps/0/screenText", fix);
        Assert.Contains("12000", fix);
    }

    [Theory]
    [InlineData("Скидка 50%", "50")]
    [InlineData("Цена 4 990 ₽", "4990")]
    [InlineData("Уже 12000 клиентов", "12000")]
    public void FindsNumbersMissingFromFacts(string text, string missing)
    {
        Assert.Equal([missing], FactCheck.MissingNumbers(text, "Доставка 490 ₽, гарантия 30 дней, 2 часа"));
    }

    [Theory]
    [InlineData("Гарантия 30 дней")]
    [InlineData("Доставка за 2 часа и 3 шага")]
    [InlineData("Доставка 490 ₽")]
    public void AcceptsNumbersFromFactsAndSmallNumbers(string text)
    {
        Assert.Empty(FactCheck.MissingNumbers(text, "Доставка 490 ₽, гарантия 30 дней, 2 часа"));
    }
}
