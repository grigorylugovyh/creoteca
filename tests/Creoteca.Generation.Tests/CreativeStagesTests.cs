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

    static readonly SiteFacts Facts = new(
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
    public async Task BriefIsBuiltFromFacts()
    {
        var chat = new FakeChatClient(ValidBrief);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("Доставка за 490 ₽", result.Value!.Offer);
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
    public async Task BriefV2HooksAreShortAndCallToActionIsSet()
    {
        var broken = BriefV2
            .Replace("\"Опять засохло растение?\"", "\"Вы опять купили растение, а оно засохло через неделю?\"")
            .Replace("\"buttonText\": \"Подобрать растение\"", "\"buttonText\": \"\"");
        var chat = new FakeChatClient(broken, BriefV2);

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model, BriefPromptV2);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/avatar/hooks/0", fix);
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
    public async Task FirstFrameMustBeTheHookFromBrief()
    {
        var broken = ScriptV3.Replace("\"Листья желтеют?\"", "\"Мы лучшие в городе\"");
        var chat = new FakeChatClient(broken, ScriptV3);

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBriefV2, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success);
        Assert.Contains("/firstFrame/text", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task FirstStepMustShowFirstFrame()
    {
        var broken = ScriptV3.Replace("\"screenText\": \"Листья желтеют?\"", "\"screenText\": \"Растения желтеют?\"");
        var chat = new FakeChatClient(broken, ScriptV3);

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBriefV2, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success);
        Assert.Contains("/steps/0/screenText", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task HookStepNeedsPainVisual()
    {
        var broken = ScriptV3.Replace("\"illustration\": \"Растение с жёлтыми листьями\"", "\"illustration\": null");
        var chat = new FakeChatClient(broken, ScriptV3);

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBriefV2, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success);
        Assert.Contains("/steps/0/illustration", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task OfferComesAfterSolutionAndScriptEndsWithButtonText()
    {
        var broken = ScriptV3
            .Replace("\"goal\": \"solution\"", "\"goal\": \"proof\"")
            .Replace("\"Зелёный дом. Подобрать растение\"", "\"Звоните нам\"");
        var chat = new FakeChatClient(broken, ScriptV3);
        var brief = ParsedBriefV2 with { CallToAction = ParsedBriefV2.CallToAction! with { Required = true } };

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, brief, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("solution", fix);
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

    [Fact]
    public async Task ConceptsV2AreBuiltOnPainWithShortHooks()
    {
        var concepts = """
            { "concepts": [
              { "id": "concept-1", "title": "Жёлтые листья", "approach": "Боль, узнавание, простое решение", "hook": "Крупно жёлтый лист", "hookText": "Листья желтеют?", "painVisual": "Жёлтый лист крупно", "structure": "боль, решение, оффер", "whyItWorks": "узнаваемый симптом" },
              { "id": "concept-2", "title": "Снова засохло", "approach": "Боль повторения", "hook": "Сухое растение", "hookText": "Опять засохло растение, которое вы купили на прошлой неделе?", "painVisual": "Сухое растение", "structure": "боль, решение, оффер", "whyItWorks": "повторяющаяся проблема" },
              { "id": "concept-3", "title": "Не живут цветы", "approach": "Боль бессилия", "hook": "Пустой подоконник", "hookText": "Цветы не живут у вас?", "painVisual": "Пустой подоконник", "structure": "боль, решение, оффер", "whyItWorks": "снимает вину" } ] }
            """;
        var chat = new FakeChatClient(concepts, concepts.Replace("Опять засохло растение, которое вы купили на прошлой неделе?", "Опять засохло растение?"));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBriefV2, "run-brief", Model, Prompts.Get("concepts", "default", 2));

        Assert.True(result.Success);
        Assert.Contains("/concepts/1/hookText", chat.Calls[1].Messages[2].Text);
        Assert.Equal("Листья желтеют?", result.Value!.Concepts[0].HookText);
    }

    static Brief LeadBrief => ParsedBriefV2 with { Lead = new("Растение приживётся, или заменим", "Гарантия 30 дней", "aware") };

    const string HookReadings = """
        { "readings": [
          { "hook": "Опять засохло растение?", "about": "растения засыхают", "audience": "у кого дома растения", "offer": "помощь с растениями" },
          { "hook": "Листья желтеют?", "about": "листья желтеют", "audience": "владельцы растений", "offer": "непонятно" },
          { "hook": "Цветы не живут у вас?", "about": "цветы гибнут", "audience": "владельцы цветов", "offer": "подбор растений" } ] }
        """;

    static string HookVerdicts(params bool[] understood) => "{ \"verdicts\": [" + string.Join(",", new[] { "Опять засохло растение?", "Листья желтеют?", "Цветы не живут у вас?" }.Select((hook, i) =>
        $$"""{ "hook": "{{hook}}", "understood": {{((understood.Length == 0 || understood[i]) ? "true" : "false")}}, "reason": "{{((understood.Length == 0 || understood[i]) ? "" : "непонятно, что предлагают")}}" }""")) + "] }";

    static string LeadBriefJson => BriefV2.Replace("\"tone\":", "\"lead\": { \"benefit\": \"Растение приживётся, или заменим\", \"proof\": \"Гарантия 30 дней\", \"awareness\": \"aware\" }, \"tone\":");

    static string RankedBrief(string proof, string firstFact = "Растения, которые не нужно спасать") => BriefV2.Replace("\"tone\":",
        "\"lead\": { \"benefit\": \"Растение приживётся, или заменим\", \"proof\": \"" + proof + "\", \"awareness\": \"aware\" }, " +
        "\"strengths\": [ { \"fact\": \"Гарантия 30 дней\", \"level\": 3 }, { \"fact\": \"" + firstFact + "\", \"level\": 1 } ], \"tone\":");

    [Fact]
    public async Task LeadIsTheStrongestRankedFact()
    {
        var chat = new FakeChatClient(RankedBrief("Гарантия 30 дней"), RankedBrief("Растения, которые не нужно спасать"), HookReadings, HookVerdicts());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, result.Value!.Strengths!.Count);
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/lead/proof", fix);
        Assert.Contains("Растения, которые не нужно спасать", fix);
    }

    [Fact]
    public async Task RankedFactsAreVerbatimAndLevelled()
    {
        var broken = RankedBrief("Растения, которые не нужно спасать", "Растения живут вечно").Replace("\"level\": 3", "\"level\": 5");
        var chat = new FakeChatClient(broken, RankedBrief("Растения, которые не нужно спасать"), HookReadings, HookVerdicts());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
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

    [Fact]
    public async Task MisreadHooksAreDroppedWhenTwoRemain()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(true, false, true));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(3, chat.Calls.Count);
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
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, verdicts);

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
        var chat = new FakeChatClient(ProductBrief("Опять засохло растение?", "Листья желтеют?", "Цветы не живут у вас?").Replace("?", ""), HookReadings.Replace("?", ""), verdicts.Replace("?", ""));

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("product", result.Value!.Avatar!.HookStyle);
        Assert.Equal(3, result.Value.Avatar.Hooks.Count);
        Assert.Contains("product", chat.Calls[2].Messages[0].Text);
    }

    [Fact]
    public async Task ProductHookDoesNotAskAboutAProblem()
    {
        var fixedBrief = ProductBrief("Опять засохло растение", "Листья желтеют", "Цветы не живут у вас");
        var chat = new FakeChatClient(ProductBrief("Опять засохло растение?", "Листья желтеют", "Цветы не живут у вас"), fixedBrief, HookReadings.Replace("?", ""), HookVerdicts().Replace("?", ""));

        await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/avatar/hooks/0", fix);
        Assert.DoesNotContain("/avatar/hooks/1", fix);
    }

    [Fact]
    public async Task BriefIsSentBackWhenFewerThanTwoHooksAreUnderstood()
    {
        var chat = new FakeChatClient(LeadBriefJson, HookReadings, HookVerdicts(true, false, false), LeadBriefJson, HookReadings, HookVerdicts());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(6, chat.Calls.Count);
        var fix = chat.Calls[3].Messages[2].Text!;
        Assert.Contains("/avatar/hooks/1", fix);
        Assert.Contains("непонятно, что предлагают", fix);
    }

    [Fact]
    public async Task BriefLeadNeedsVerbatimProofAndKnownAwareness()
    {
        var good = BriefV2.Replace("\"tone\":", "\"lead\": { \"benefit\": \"Растение приживётся, или заменим\", \"proof\": \"Гарантия 30 дней\", \"awareness\": \"aware\" }, \"tone\":");
        var broken = good.Replace("\"proof\": \"Гарантия 30 дней\"", "\"proof\": \"Живут вечно\"").Replace("\"awareness\": \"aware\"", "\"awareness\": \"maybe\"");
        var chat = new FakeChatClient(broken, good, HookReadings, HookVerdicts());

        var result = await new BriefStage(Runner(chat), Prompts).RunAsync(Facts, "run-ingest", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("Гарантия 30 дней", result.Value!.Lead!.Proof);
        var fix = chat.Calls[1].Messages[2].Text!;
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
    public async Task ScriptPutsTheLeadProofInTheFirstTwoSteps()
    {
        var late = ScriptV3.Replace("\"goal\": \"solution\"", "\"goal\": \"benefit\"");
        var early = late.Replace("\"screenText\": \"Растение снова погибает\"", "\"screenText\": \"Гарантия 30 дней на растение\"");
        var chat = new FakeChatClient(late, early, Claims());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, LeadBrief, ParsedConcept, 15, "run-concepts", Model, ScriptPromptV3);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("Гарантия 30 дней", fix);
        Assert.DoesNotContain("solution", fix);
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

    [Fact]
    public async Task ConceptLinesFitTheShortVideoAndTheHeroChangesState()
    {
        var crowded = "[" + string.Join(",", Enumerable.Range(0, 8).Select(i => "{\"text\":\"Растения погибают у вас каждый раз\",\"short\":true}")) + ",{\"text\":\"Скидка 70% на всё\",\"short\":true}]";
        var chat = new FakeChatClient(LinedConcepts(crowded, """{"object":"лист","states":["зелёный"]}"""), LinedConcepts());

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var fix = chat.Calls[1].Messages[2].Text!;
        Assert.Contains("/concepts/0/lines: ", fix);
        Assert.Contains("/concepts/0/lines/8", fix);
        Assert.Contains("/concepts/0/hero", fix);
        Assert.Equal(["зелёный", "жёлтый", "снова зелёный"], result.Value!.Concepts[0].Hero!.States);
    }

    [Fact]
    public async Task ConceptLinesCarryTheLeadProofEarly()
    {
        var early = ConceptLines.Replace("Подберём растение под ваш подоконник", "Гарантия 30 дней на каждое растение");
        var chat = new FakeChatClient(LinedConcepts(), LinedConcepts(early));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, LeadBrief, "run-brief", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("Гарантия 30 дней", chat.Calls[1].Messages[2].Text);
    }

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

    [Fact]
    public async Task ConceptsMustDiffer()
    {
        var duplicate = Concepts(3).Replace("Идея 3", "Идея 1");
        var chat = new FakeChatClient(duplicate, Concepts(3));

        var result = await new ConceptsStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, "run-brief", Model);

        Assert.True(result.Success);
        Assert.Contains("/concepts/2/title", chat.Calls[1].Messages[2].Text);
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
    public async Task ScriptTextMustFitDurationWithTransitions()
    {
        const string dense = """
            {
              "conceptId": "concept-2",
              "steps": [
                { "id": "step-1", "goal": "hook", "screenText": "Ваши растения желтеют и сохнут на подоконнике каждую весну?", "visualIdea": "Фикус", "assets": [], "illustration": "Фикус", "duration": 3.5, "emotion": "тревога" },
                { "id": "step-2", "goal": "solution", "screenText": "Мы подберём растение под свет вашей комнаты и характер", "visualIdea": "Монстера", "assets": [], "illustration": null, "duration": 3.5, "emotion": "облегчение" },
                { "id": "step-3", "goal": "proof", "screenText": "Каждое растение приезжает здоровым и уже привыкшим к квартире", "visualIdea": "Оранжерея", "assets": [], "illustration": null, "duration": 3.5, "emotion": "доверие" },
                { "id": "step-4", "goal": "cta", "screenText": "Оставьте заявку и получите подборку растений для своей квартиры", "visualIdea": "Кнопка", "assets": [], "illustration": null, "duration": 3.5, "emotion": "решимость" }
              ]
            }
            """;
        var chat = new FakeChatClient(dense, Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 12, "run-concepts", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        var fix = chat.Calls[1].Messages.Last().Text;
        Assert.Contains("/steps: on-screen text needs at least 14.0 s", fix);
        Assert.Contains("12 s", fix);
        Assert.Contains("4 шагов — до 30 слов", chat.Calls[0].Messages[0].Text);
    }

    [Fact]
    public async Task ScriptStepLeavesTimeForTransition()
    {
        var chat = new FakeChatClient(Script().Replace("\"duration\": 3,", "\"duration\": 1,"), Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 15, "run-concepts", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("/steps/0/duration: 2 words of screenText need at least 0.7 s to read plus 0.5 s for the transition", chat.Calls[1].Messages.Last().Text);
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

    [Fact]
    public async Task ScriptStepMustBeLongEnoughToRead()
    {
        var chat = new FakeChatClient(
            Script().Replace("\"screenText\": \"Подобрать растение\", \"visualIdea\": \"Логотип и кнопка\", \"assets\": [\"image-1\"], \"illustration\": null, \"duration\": 4",
                "\"screenText\": \"Подобрать растение под ваш подоконник с гарантией и доставкой\", \"visualIdea\": \"Логотип и кнопка\", \"assets\": [\"image-1\"], \"illustration\": null, \"duration\": 1.5"),
            Script());

        var result = await new ScriptStage(Runner(chat), Prompts).RunAsync(Facts, ParsedBrief, ParsedConcept, 15, "run-concepts", Model);

        Assert.True(result.Success);
        Assert.Contains("/steps/3/duration", chat.Calls[1].Messages[2].Text);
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
