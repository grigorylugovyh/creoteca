using System.Text.Json.Nodes;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Xunit;

namespace Creoteca.Generation.Tests;

public class SceneDirectionStageTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));
    static readonly Creoteca.Render.Capture.RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["1x1"], [30]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

    static readonly SiteFacts Facts = new(
        "https://3-day.ru/", "landing", "Третий день", "ru", "Уход за растениями в офисе",
        [], [], [], "дружелюбный", [], null, [], [], new SitePalette("#1F3A2B", "#F3F0E6", "#8CC26F"), "logo",
        [
            new SiteAsset("image-19", "image", "content", "assets/photo-greenhouse.jpg", "офис", 1600, 900, null),
            new SiteAsset("image-16", "image", "content", "assets/gallery-1.jpg", "команда", 1200, 800, null),
            new SiteAsset("logo", "svg", "logo", "assets/leaf-logo.svg", "логотип", 200, 200, null),
        ],
        Repo.Path("fixtures/scenes"),
        Figures: [new SiteFigure("от 1 000 ₽", "price", "Онлайн-консультация", "Онлайн-консультация от 1 000 ₽", false)]);

    static readonly Brief Brief = new(ProductName: "Третий день", Contacts: BriefContacts.From(Facts) with { Emails = ["hello@3-day.ru"] }, MainOffer: new("Онлайн-консультация от 1 000 ₽", 1000, "RUB"));

    static readonly VideoScript Script = new("concept-1",
    [
        new("s1", "hook", "Листья в офисе желтеют?", "", [], null, 2.5, ""),
        new("s2", "benefit", "Разберём, почему растения грустят", "", [], null, 4, ""),
        new("s3", "proof", "Смотрим свет, полив и почву", "", [], null, 3.5, ""),
        new("s4", "proof", "Пишем понятную инструкцию", "", [], null, 4, ""),
        new("s5", "proof", "Работаем по договору и счёту", "", [], null, 4, ""),
        new("s6", "proof", "Каждый месяц — письменный отчёт", "", [], null, 3.5, ""),
        new("s7", "offer", "Онлайн-консультация от 1 000 ₽", "", [], null, 4.5, ""),
        new("s8", "brand", "Третий день", "", [], null, 4, ""),
    ]);

    static readonly HashSet<string> Short = ["s1", "s2", "s7", "s8"];

    static string Reply => File.ReadAllText(Repo.Path("fixtures/fake-llm/direction-scenes.txt"));

    static string Changed(Action<JsonObject> change)
    {
        var reply = JsonNode.Parse(Reply)!.AsObject();
        change(reply);
        return reply.ToJsonString();
    }

    static JsonObject Element(JsonObject plan, string id) =>
        plan["scenes"]!.AsArray().SelectMany(s => s!["elements"]!.AsArray()).Single(e => (string)e!["id"]! == id)!.AsObject();

    static (SceneDirectionStage Stage, RunStore Runs) Create(FakeChatClient chat)
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        return (new SceneDirectionStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts), runs);
    }

    static Task<StageResult<SceneProject>> Run(SceneDirectionStage stage) =>
        stage.RunAsync(Facts, Brief, Script, Short, Target, "run-script", Model);

    static async Task<(string Notes, SceneProject Project)> NoteAfter(Action<JsonObject> breakIt, params string[] judge)
    {
        var chat = new FakeChatClient([Changed(breakIt), .. judge]);
        var (stage, _) = Create(chat);
        var result = await Run(stage);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(1 + judge.Length, chat.Calls.Count);
        return (string.Join("\n", result.Warnings ?? []), result.Value!);
    }

    static async Task<string> FixAfter(Action<JsonObject> breakIt)
    {
        var chat = new FakeChatClient(Changed(breakIt), Reply);
        var (stage, _) = Create(chat);
        var result = await Run(stage);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, chat.Calls.Count);
        return chat.Calls[1].Messages[^1].Text!;
    }

    [Fact]
    public async Task DirectsScenesAndSavesTheProject()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, runs) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        var project = Path.Combine(runs.Root, result.RunId, "project");
        var saved = SceneProject.Load(Path.Combine(project, SceneProject.FileName));
        Assert.Equal("assets/photo-greenhouse.jpg", saved.Assets["image-19"]);
        Assert.True(File.Exists(Path.Combine(project, "assets", "photo-greenhouse.jpg")));
        Assert.True(File.Exists(Path.Combine(project, "assets", "leaf-logo.svg")));
        var logo = saved.Plan.Scenes.SelectMany(s => s.Elements).Single(e => e.Id == "poster-logo");
        Assert.Equal(1, logo.Ratio);
        Assert.Null(logo.MaxWidth);
        Assert.Equal("figure", saved.Plan.Scenes.SelectMany(s => s.Elements).Single(e => e.Id == "offer-price").Font);
        Assert.Equal(DirectionStage.DefaultFigureFont, saved.Plan.Fonts.Figure);
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains(SceneChecks.Rules[0].Text, prompt);
        Assert.Contains(".safe в 9x16", prompt);
        Assert.Contains("- s1: Листья в офисе желтеют? — входит в 15 с", prompt);
        Assert.Contains("- s3: Смотрим свет, полив и почву — только в 30 с", prompt);
        Assert.Contains("slideUp", prompt);
        Assert.Contains("crossfade", prompt);
        Assert.DoesNotContain("speed-streak", prompt);
        Assert.DoesNotContain("numberCountUp", prompt);
        Assert.Contains("Главный предмет в итоговом состоянии", prompt);
        Assert.Contains("предмет в кадре с первого кадра", prompt);
        Assert.Contains("главный предмет — от 45% короткой стороны кадра в квадрате и 60% ширины в высоком кадре", prompt);
        Assert.DoesNotContain("{{", prompt);
    }

    [Fact]
    public async Task PriceDoesNotCountUpThroughNumbersThatAreNotOnTheSite()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, runs) = Create(chat);

        var result = await Run(stage);

        var price = result.Value!.Plan.Scenes.SelectMany(s => s.Elements).Single(e => e.Id == "offer-price");
        Assert.Equal("fade", price.Enter!.Preset);
        Assert.Contains(result.Warnings!, w => w.Contains("#offer-price") && w.Contains("numberCountUp"));
    }

    [Fact]
    public async Task NoTextCountsUpThroughNumbersThatAreNotOnTheSite()
    {
        var chat = new FakeChatClient(Changed(p => Element(p, "team-report")["enter"] = JsonNode.Parse("""{ "preset": "numberCountUp", "at": 4.1 }""")));
        var (stage, runs) = Create(chat);

        var result = await Run(stage);

        var report = result.Value!.Plan.Scenes.SelectMany(s => s.Elements).Single(e => e.Id == "team-report");
        Assert.Equal("fade", report.Enter!.Preset);
        Assert.Contains(result.Warnings!, w => w.Contains("#team-report") && w.Contains("numberCountUp"));
    }

    [Fact]
    public async Task DirectorGetsTheFinaleDecidedByTheOffer()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, _) = Create(chat);

        await Run(stage);

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Финал: оффер «Онлайн-консультация от 1 000 ₽», цена «от 1 000 ₽».", prompt);
        Assert.Contains("- от 1 000 ₽ — Онлайн-консультация; звучит в шаге s7", prompt);
    }

    [Fact]
    public async Task OfferWithoutAPriceGetsAFinaleWithoutSums()
    {
        var chat = new FakeChatClient(Reply, Reply, Reply);
        var (stage, _) = Create(chat);
        var brief = Brief with { MainOffer = new("Бесплатная консультация по уходу за растениями", null, null) };
        var facts = Facts with { Figures = [new SiteFigure("41 543 ₽", "amount", "Средний размер компенсации", "Средний размер компенсации — 41 543 ₽", false)] };

        await stage.RunAsync(facts, brief, Script, Short, Target, "run-script", Model);

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("Финал: оффер «Онлайн-консультация от 1 000 ₽». У оффера нет цены: в финале нет сумм и процентов, главная надпись финала — оффер.", prompt);
        Assert.Contains("- 41 543 ₽ — Средний размер компенсации; в сценарии не звучит", prompt);
    }

    [Fact]
    public async Task PriceThatTheOfferLineDoesNotShowStaysOutOfTheFinale()
    {
        var chat = new FakeChatClient(Reply, Reply, Reply);
        var (stage, _) = Create(chat);
        var script = Script with { Steps = [.. Script.Steps.Select(s => s.Id == "s7" ? s with { ScreenText = "Онлайн-консультация бесплатно" } : s)] };

        await stage.RunAsync(Facts, Brief, script, Short, Target, "run-script", Model);

        Assert.Contains("Финал: оффер «Онлайн-консультация бесплатно». У оффера нет цены: в финале нет сумм и процентов, главная надпись финала — оффер.", chat.Calls[0].Messages[0].Text);
    }

    [Theory]
    [InlineData("8 (800) 500-01-96", false)]
    [InlineData("+7 (343) 312 38 27", false)]
    [InlineData("Компенсация 50–500 тыс. ₽", true)]
    public void PhoneNumberIsNotAFigure(string text, bool holds)
    {
        var figures = new List<SiteFigure> { new("50–500 тыс. ₽", "range", "Компенсация", "Компенсация 50–500 тыс. ₽", false), new("312 ₽", "price", "цена", "312 ₽", false) };

        var errors = DirectionStage.FigureErrors([new PlanElement("x", "надпись", "смысл", null, new PlanMove(0, "fade", 0.5), Text: text)], figures);

        Assert.Equal(holds, errors.Any(e => e.Contains("holds the figure")));
    }

    [Fact]
    public async Task OfferLineWithAFigureIsSplitByTheDirectorFromTheStart()
    {
        var chat = new FakeChatClient(Reply, Reply, Reply);
        var (stage, _) = Create(chat);
        var script = Script with { Steps = [.. Script.Steps.Select(s => s.Id == "s7" ? s with { ScreenText = "Консультация со скидкой до 60%" } : s)] };
        var facts = Facts with { Figures = [.. Facts.Figures!, new SiteFigure("до 60 %", "percent", "скидка", "скидки до 60%", false)] };

        await stage.RunAsync(facts, Brief, script, Short, Target, "run-script", Model);

        Assert.Contains("В строке оффера фигура «до 60 %»: поставь её отдельным элементом ровно «до 60 %», остальные слова — рядом.", chat.Calls[0].Messages[0].Text);
    }

    static readonly Dictionary<string, string> Axes = new()
    {
        ["structure"] = "scenes", ["opening"] = "type-hit", ["finale"] = "hero-rest", ["peak"] = "at-offer", ["background"] = "site-photo",
        ["camera"] = "push-in", ["layout"] = "center", ["tempo"] = "even", ["twist"] = "giant-word", [Directing.Accent] = "carry",
    };

    [Fact]
    public async Task ChosenAxesReachThePromptAndTheRun()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, runs) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Short, Target, "run-script", Model, axes: Axes, seed: 17);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains(Directing.Describe(Creoteca.Render.Dictionaries.Vocabularies.Default, Axes), prompt);
        Assert.Contains("стеклянные карточки", prompt);
        Assert.Contains("до 6 слов", prompt);
        Assert.Equal("type-hit", runs.LoadInput<Dictionary<string, string>>(result.RunId, "axes")["opening"]);
        Assert.Equal(17, runs.LoadInput<int>(result.RunId, "seed"));
    }

    [Fact]
    public async Task StructureThatIgnoresTheChosenAxisIsANote()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Short, Target, "run-script", Model, axes: new Dictionary<string, string>(Axes) { ["structure"] = "one-scene" });

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains(result.Warnings!, w => w.Contains("/structure"));
    }

    [Fact]
    public async Task AccentDeviceMissingFromTheDevicesIsANote()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, Short, Target, "run-script", Model, axes: new Dictionary<string, string>(Axes) { [Directing.Accent] = "stamp" });

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        Assert.Contains(result.Warnings!, w => w.Contains("stamp"));
    }

    [Fact]
    public async Task SmallHeadlineIsRaisedByCodeNotRetried()
    {
        var chat = new FakeChatClient(Changed(p => p["scenes"]![0]!["layout"] = p["scenes"]![0]!["layout"]!.GetValue<string>().Replace("font-size: 7cqw", "font-size: 4.5cqw")));
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        var raised = result.Value!.Plan.Scenes[0].Elements.First(e => e.Id == "hook-text");
        var compiled = await SceneCompiler.CompileAsync(result.Value.Plan, Target, Repo.Path("fixtures/scenes"), result.Value.Assets);
        Assert.True(compiled.Elements.First(e => e.Id == raised.Id).FontSize > 60);
    }

    [Fact]
    public void EveryRuleIsInThePrompt()
    {
        var prompt = Prompts.Latest("direction", "scenes").Body;
        Assert.Contains("{{rules}}", prompt);
        foreach (var rule in SceneDirectionStage.Rules(Target))
            Assert.False(string.IsNullOrWhiteSpace(rule.Text), rule.Code);
        Assert.Contains(SceneDirectionStage.Rules(Target), r => r.Code == "scenes.asset");
        Assert.Contains(SceneDirectionStage.Rules(Target), r => r.Code == "plan.finale");
        Assert.Contains(SceneDirectionStage.Rules(Target), r => r.Code == "scenes.hook");
    }

    [Fact]
    public void ShortStepsAreTheLinesOfTheConceptMarkedShort()
    {
        var concept = new Concept("c1", "", "", "", "", "", Lines:
        [
            new("Листья в офисе желтеют?", true),
            new("Смотрим свет, полив и почву", false),
            new("Онлайн-консультация от 1 000 ₽", true),
        ]);

        var steps = SceneDirectionStage.ShortSteps(concept, Script);

        Assert.Equal(["s1", "s7"], steps.Order());
    }

    [Fact]
    public void WithoutConceptLinesEveryStepIsShort() =>
        Assert.Equal(Script.Steps.Count, SceneDirectionStage.ShortSteps(new Concept("c1", "", "", "", "", ""), Script).Count);

    [Fact]
    public async Task SceneCheckOfAStochasticPlanIsANote() =>
        Assert.Contains("/scenes/0/steps/0/beat", (await NoteAfter(p => p["scenes"]![0]!["steps"]![0]!["beat"] = 2)).Notes);

    [Fact]
    public async Task PosterWithoutTheLogoIsANote() =>
        Assert.Contains("logo", (await NoteAfter(p =>
        {
            var poster = p["scenes"]![5]!["elements"]!.AsArray();
            poster.Remove(poster.Single(e => (string)e!["id"]! == "poster-logo"));
        })).Notes);

    [Fact]
    public async Task UnknownSiteAssetGoesBack() =>
        Assert.Contains("image-99", await FixAfter(p => Element(p, "team-photo")["asset"] = "image-99"));

    [Fact]
    public async Task SmallMechanicsAreMendedByTheCode()
    {
        var (notes, project) = await NoteAfter(p =>
        {
            Element(p, "team-report")["enter"] = JsonNode.Parse("""{ "preset": "warpDrive", "beat": 1 }""");
            Element(p, "team-text")["id"] = "team-report";
        });

        var elements = project.Plan.Scenes.SelectMany(s => s.Elements).ToList();
        Assert.Equal(elements.Count, elements.Select(e => e.Id).Distinct().Count());
        Assert.DoesNotContain(elements, e => e.Enter?.Preset == "warpDrive");
        Assert.Contains("warpDrive", notes);
        Assert.Contains("team-report-2", notes);
    }

    [Fact]
    public async Task TextOnAnElementOfAnotherSceneLosesIt()
    {
        var (notes, project) = await NoteAfter(p => Element(p, "team-text")["on"] = "hook-leaf");

        Assert.Null(project.Plan.Scenes.SelectMany(s => s.Elements).Single(e => e.Id == "team-text").On);
        Assert.Contains("#team-text", notes);
    }

    [Fact]
    public async Task TextsThatTheCodeCannotMoveApartGoBack()
    {
        var message = await FixAfter(p => p["scenes"]![5]!["layout"] = p["scenes"]![5]!["layout"]!.GetValue<string>() + """ .safe { display: grid; place-items: center; } [data-slot="poster-brand"], [data-slot="poster-price"] { grid-area: 1 / 1; }""");

        Assert.Contains("#poster-brand overlaps #poster-price", message);
        Assert.Contains("[1x1]", message);
    }

    [Fact]
    public async Task DeviceThatNeedsItsOwnCodeIsANote() =>
        Assert.Contains("tape", (await NoteAfter(p => p["devices"]![0]!["id"] = "tape")).Notes);

    [Fact]
    public async Task OversizedTextIsFittedByCodeWithoutTheModel()
    {
        var chat = new FakeChatClient(Changed(p => p["scenes"]![0]!["layout"] = p["scenes"]![0]!["layout"]!.GetValue<string>().Replace("font-size: 7cqw", "font-size: 30cqw")));
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task LayoutThatCodeCannotFixIsANoteWithSceneAndFormat()
    {
        var message = (await NoteAfter(p => p["scenes"]![0]!["layout"] = p["scenes"]![0]!["layout"]!.GetValue<string>().Replace("width: 40cqw; aspect-ratio: 4 / 5;", ""))).Notes;

        Assert.Contains("/scenes/0", message);
        Assert.Contains("[1x1]", message);
        Assert.Contains("hook-leaf", message);
    }

    [Fact]
    public async Task PurposeThatSaysNoButtonIsNotClickbait()
    {
        var chat = new FakeChatClient(Changed(p => Element(p, "offer-label")["purpose"] = "направить к заявке без кнопки"));
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Theory]
    [InlineData("призыв читается как следующее действие, а не как кнопка")]
    [InlineData("заявка без кнопки")]
    [InlineData("нет кнопок и курсоров")]
    [InlineData("Никаких вспышек, пульсаций и интерфейсных курсоров")]
    [InlineData("никаких кнопок, курсоров, стрелок и надписей")]
    public async Task NegatedButtonInTheFrameIsNotClickbait(string frame)
    {
        var chat = new FakeChatClient(Changed(p => p["scenes"]![4]!["steps"]![0]!["frame"] = frame));
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task CodeSplitsAFigureOutOfItsText()
    {
        var chat = new FakeChatClient(Changed(p => Element(p, "team-report")["text"] = "Отчёт и консультация от 1000₽"), """{ "claims": [ { "stepId": "team-report", "supported": true, "reason": "" } ] }""");
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.DoesNotContain(chat.Calls.Skip(1), c => c.Messages[^1].Text!.Contains("holds the figure"));
        var team = result.Value!.Plan.Scenes.Single(s => s.Elements.Any(e => e.Id == "team-report"));
        Assert.Equal("Отчёт и консультация", team.Elements.Single(e => e.Id == "team-report").Text);
        var figure = team.Elements.Single(e => e.Id == "team-report-figure");
        Assert.Equal(("от 1 000 ₽", "figure"), (figure.Text, figure.Font));
        Assert.Contains(result.Warnings!, w => w.Contains("#team-report") && w.Contains("от 1 000 ₽"));
    }

    [Fact]
    public async Task ClockwiseIsNotAnArrow()
    {
        var chat = new FakeChatClient(Changed(p => p["graphics"]!.AsObject().First().Value!["what"] = "лист, слегка наклонённый против часовой стрелки"));
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task PriceFromAScriptLineIsBackedByTheSite()
    {
        var chat = new FakeChatClient(Changed(p => Element(p, "team-report")["text"] = "Отчёт за 99 ₽"));
        var (stage, _) = Create(chat);
        var script = Script with { Steps = [.. Script.Steps.Select(s => s.Id == "s6" ? s with { ScreenText = "Отчёт за 99 ₽" } : s)] };

        var result = await stage.RunAsync(Facts, Brief, script, Short, Target, "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task ProseOfTheDirectorIsNotCheckedForButtons()
    {
        var chat = new FakeChatClient(Changed(p =>
        {
            p["motion"] = "взгляд ведёт за собой, как курсор";
            p["scenes"]![4]!["steps"]![0]!["frame"] = "как стрелка компаса, строка указывает на лист";
        }));
        var (stage, _) = Create(chat);

        var result = await Run(stage);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task GraphicThatDrawsAButtonIsANote() =>
        Assert.Contains("/graphics/", (await NoteAfter(p => p["graphics"]!.AsObject().First().Value!["what"] = "лист и кнопка «Заказать» под ним")).Notes);

    [Fact]
    public async Task ButtonInTheFrameIsANote() =>
        Assert.Contains("кнопк", (await NoteAfter(p => Element(p, "offer-label")["what"] = "кнопка заявки")).Notes);

    [Fact]
    public async Task DirectionRunsWithLowReasoning()
    {
        var chat = new FakeChatClient(Reply);
        var (stage, _) = Create(chat);

        await Run(stage);

        var raw = Assert.IsType<OpenAI.Chat.ChatCompletionOptions>(chat.Calls[0].Options!.RawRepresentationFactory!(chat));
        Assert.Equal(OpenAI.Chat.ChatReasoningEffortLevel.Low, raw.ReasoningEffortLevel);
    }

    [Fact]
    public async Task EveryErrorIsRecordedInTheRun()
    {
        var chat = new FakeChatClient(Changed(p => { Element(p, "team-photo")["asset"] = "image-99"; Element(p, "team-text")["graphic"] = "nowhere"; Element(p, "team-text").AsObject().Remove("text"); }), Reply);
        var (stage, runs) = Create(chat);

        var result = await Run(stage);

        var errors = runs.Load(result.RunId).Attempts[0].Errors;
        Assert.Contains(errors, e => e.Contains("image-99"));
        Assert.Contains(errors, e => e.Contains("nowhere"));
    }

    [Fact]
    public async Task OtherContactsAreANote() =>
        Assert.Contains("hello@3-day.ru", (await NoteAfter(p => Element(p, "team-report")["text"] = "Пишите hello@3-day.ru",
            """{ "claims": [ { "stepId": "team-report", "supported": true, "reason": "" } ] }""")).Notes, StringComparison.Ordinal);
}
