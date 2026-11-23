using System.Text.Json;
using System.Text.Json.Nodes;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Models;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class DirectionStageTests
{
    const string Model = "anthropic/claude-haiku-5.5";
    static readonly ModelCatalog Catalog = ModelCatalog.Parse(File.ReadAllText(Repo.Path("fixtures/openrouter/models.json")));
    static readonly PromptRegistry Prompts = new(Repo.Path("prompts"));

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

    static JsonObject Valid() => JsonNode.Parse("""
        {
          "metaphor": "Жёлтый лист на рабочем столе снова становится зелёным",
          "motif": "лист",
          "mood": "спокойная забота",
          "palette": { "background": "#F4F7F2", "text": "#0F2A1F", "accent": "#3E8E5A", "extra": ["#E7B923"] },
          "fonts": { "heading": "Manrope", "body": "Inter" },
          "motion": "мягкие вплывания на expo.out, лист переносится между шагами",
          "signature": "жёлтый лист перелетает к цене и зеленеет",
          "devices": [
            { "id": "carry", "purpose": "лист связывает боль и решение", "step": "step-1" },
            { "id": "counter", "purpose": "цена доставки как аргумент", "step": "step-2" }
          ],
          "rhythm": "тихо — удар — пауза на цене — финал",
          "storyboard": [
            { "stepId": "step-1", "frame": "жёлтый лист и вопрос", "transition": "лист уезжает вправо и зеленеет",
              "start": 0, "end": 4, "subject": "жёлтый лист крупно", "scale": "full", "layers": "фон: стол с зерном; основное: лист; акценты: линия и подпись",
              "elements": [ { "what": "вопрос", "verb": "стоит с первого кадра" }, { "what": "лист", "verb": "качается" }, { "what": "линия стола", "verb": "прорисовывается" } ],
              "transitionType": "carry" },
            { "stepId": "step-2", "frame": "цена считается", "transition": "фон заливается зелёным",
              "start": 4, "end": 10, "subject": "цена доставки", "scale": "large", "layers": "фон: зелёная заливка; основное: цена; акценты: штамп",
              "elements": [ { "what": "цена", "verb": "считается" }, { "what": "штамп", "verb": "врезается" }, { "what": "фон", "verb": "заливается" } ],
              "transitionType": "color-dip" },
            { "stepId": "step-3", "frame": "бренд и призыв", "transition": "финал держится до конца",
              "start": 10, "end": 15, "subject": "призыв", "scale": "medium", "layers": "фон: светлый; основное: бренд и призыв; акценты: свечение",
              "elements": [ { "what": "бренд", "verb": "выезжает" }, { "what": "призыв", "verb": "проявляется" }, { "what": "свечение", "verb": "дышит" } ],
              "transitionType": "hold" }
          ]
        }
        """)!.AsObject();

    static (DirectionStage Stage, RunStore Runs) Create(FakeChatClient chat)
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        return (new DirectionStage(new StageRunner(new LlmClient(chat, Catalog), runs), Prompts), runs);
    }

    static async Task<IReadOnlyList<string>> NotesAfter(Action<JsonObject> breakIt)
    {
        var plan = Valid();
        breakIt(plan);
        var chat = new FakeChatClient(plan.ToJsonString());
        var (stage, _) = Create(chat);
        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
        return result.Warnings!;
    }

    static async Task<string> FixAfter(Action<JsonObject> breakIt)
    {
        var broken = Valid();
        breakIt(broken);
        var chat = new FakeChatClient(broken.ToJsonString(), Valid().ToJsonString());
        var (stage, _) = Create(chat);
        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        return chat.Calls[1].Messages[2].Text!;
    }

    [Fact]
    public async Task HookSceneOfAFormatEndsWithinThreeSeconds()
    {
        var hooked = Valid();
        hooked["storyboard"]![0]!["end"] = 2.5;
        hooked["storyboard"]![1]!["start"] = 2.5;
        var chat = new FakeChatClient(Valid().ToJsonString(), hooked.ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model, adFormat: "demo");

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("### demo", chat.Calls[0].Messages[0].Text);
        Assert.DoesNotContain("### unboxing", chat.Calls[0].Messages[0].Text);
        Assert.Contains("/storyboard/0/end", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public void CatalogListsDevicesWithSections()
    {
        var devices = Creoteca.Render.Dictionaries.Vocabularies.Default.Devices;

        Assert.Contains("tape", devices.Ids);
        Assert.Contains("carry", devices.Ids);
        Assert.StartsWith("### tape", devices.Catalog(["tape"]));
        Assert.DoesNotContain("### carry", devices.Catalog(["tape"]));
    }

    [Fact]
    public async Task AcceptsDirectionWithCatalogDevices()
    {
        var chat = new FakeChatClient(Valid().ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("лист", result.Value!.Motif);
        Assert.Equal(["carry", "counter"], result.Value.Devices.Select(d => d.Id));
        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("### tape", prompt);
        Assert.Contains("step-2", prompt);
        Assert.Contains("#7BD389", prompt);
        Assert.NotNull(chat.Calls[0].Options!.ResponseFormat);
    }

    [Fact]
    public async Task UnknownDeviceIsSentBack() =>
        Assert.Contains("/devices/1/id", await FixAfter(d => d["devices"]![1]!["id"] = "confetti"));

    [Fact]
    public async Task TooManyDevicesAreSentBack() =>
        Assert.Contains("/devices: ", await FixAfter(d =>
        {
            foreach (var id in new[] { "tape", "glow", "steps", "timer", "line-draw", "price-strike" })
                d["devices"]!.AsArray().Add(new JsonObject { ["id"] = id, ["purpose"] = "акцент", ["step"] = "step-2" });
        }));

    [Fact]
    public async Task DeviceNeedsKnownStep()
    {
        var fix = await FixAfter(d => d["devices"]![1]!["step"] = "step-9");

        Assert.Contains("/devices/1/step", fix);
    }

    [Fact]
    public async Task StoryboardCoversEveryStepInOrder() =>
        Assert.Contains("/storyboard", await FixAfter(d => d["storyboard"]!.AsArray().RemoveAt(1)));

    [Fact]
    public async Task BeatsMustCoverDurationWithoutGaps()
    {
        var fix = await FixAfter(d =>
        {
            d["storyboard"]![1]!["start"] = 5;
            d["storyboard"]![2]!["end"] = 14;
        });

        Assert.Contains("/storyboard/1/start", fix);
        Assert.Contains("/storyboard/2/end", fix);
    }

    [Fact]
    public async Task InterfaceElementsAreSentBack()
    {
        var fix = await FixAfter(d =>
        {
            d["storyboard"]![2]!["frame"] = "бренд и красная кнопка с курсором";
            d["signature"] = "стрелка указывает на цену";
        });

        Assert.Contains("/storyboard/2/frame", fix);
        Assert.Contains("/signature", fix);
        Assert.Contains("clickbait", fix);
    }

    [Fact]
    public async Task CheckboxesAreAllowed()
    {
        var plan = Valid();
        plan["signature"] = "галочки ставятся в чекбоксы списка";
        var chat = new FakeChatClient(plan.ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task ConditionsOnReleaseAreNotesNotRetries()
    {
        var notes = await NotesAfter(d =>
        {
            d["motion"] = "Перед производством уточнить зону доставки; до получения этих данных версия не допускается к публикации.";
            d["storyboard"]![1]!["frame"] = "цена, условия согласовать с владельцем";
        });

        Assert.Contains(notes, n => n.StartsWith("/motion"));
        Assert.Contains(notes, n => n.StartsWith("/storyboard/1/frame"));
    }

    [Fact]
    public async Task UserWishesReachTheDirectionPrompt()
    {
        var chat = new FakeChatClient(Valid().ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model, wishes: "в финале название и роллы катятся");

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Contains("в финале название и роллы катятся", chat.Calls[0].Messages[0].Text);
    }

    [Fact]
    public async Task ProductInterfaceThatDoesNotInviteAClickIsAllowed()
    {
        var shown = Valid();
        shown["storyboard"]![1]!["frame"] = "карточка товара на маркетплейсе, панель поиска находит совпадение, окно приложения с уведомлением";
        var chat = new FakeChatClient(shown.ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task HeroObjectReachesThePromptAndStructureIsKnown()
    {
        var odd = Valid();
        odd["structure"] = "slides";
        var good = Valid();
        good["structure"] = "scenes";
        var chat = new FakeChatClient(odd.ToJsonString(), good.ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model, hero: new HeroObject("лист фикуса", ["зелёный", "жёлтый", "снова зелёный"]));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("scenes", result.Value!.Structure);
        Assert.Contains("лист фикуса", chat.Calls[0].Messages[0].Text);
        Assert.Contains("/structure", chat.Calls[1].Messages[2].Text);
    }

    [Fact]
    public async Task TimedEventsStayInsideTheirBeat()
    {
        static JsonArray Events(params (double At, string Id, string Kind)[] events) =>
            [.. events.Select(e => (JsonNode)new JsonObject { ["at"] = e.At, ["id"] = e.Id, ["element"] = "элемент", ["action"] = "появляется", ["kind"] = e.Kind })];
        var fix = await FixAfter(d =>
        {
            d["storyboard"]![0]!["events"] = Events((0, "hook-title", "hold"), (5.5, "own-card", "enter"));
            d["storyboard"]![1]!["events"] = Events((4.5, "Price Tag", "enter"), (6, "price-tag", "jump"));
            d["storyboard"]![2]!["events"] = Events((10, "brand", "enter"), (12, "brand-line", "enter"), (14, "brand", "hold"));
        });

        Assert.Contains("/storyboard/0/events/1/at", fix);
        Assert.Contains("/storyboard/1/events/0/id", fix);
        Assert.Contains("/storyboard/1/events/1/kind", fix);
        Assert.DoesNotContain("/storyboard/2/events", fix);
    }

    [Fact]
    public void ShotListShowsScenesAndEventsBySecond()
    {
        var direction = JsonSerializer.Deserialize<CreativeDirection>(Valid().ToJsonString(), JsonSerializerOptions.Web)!;
        var beat = direction.Storyboard[0] with { Events = [new(0.8, "copy-card", "карточка «Свитер · Чужой магазин»", "въезжает справа", "enter")] };
        var list = DirectionStage.ShotList(direction with { Storyboard = [beat, .. direction.Storyboard.Skip(1)] }, Script);

        Assert.Contains("0–4 с · step-1 · Листья желтеют?", list);
        Assert.Contains("0.8  карточка «Свитер · Чужой магазин» — въезжает справа  #copy-card", list);
    }

    static JsonArray Registry() => JsonNode.Parse("""
        [
          { "id": "hook-title", "what": "заголовок", "text": "Листья желтеют?", "purpose": "называет ситуацию", "place": "верх по центру, 80 % ширины", "enter": { "at": 0, "how": "стоит с первого кадра", "duration": 0 }, "exit": { "at": 3.6, "how": "растворяется", "duration": 0.3 } },
          { "id": "leaf", "what": "жёлтый лист", "purpose": "показывает проблему и зеленеет с решением", "place": "центр, 60 % ширины", "enter": { "at": 0, "how": "стоит с первого кадра", "duration": 0 }, "changes": [ { "at": 3, "what": "зеленеет" } ], "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
          { "id": "price", "what": "цена доставки", "text": "Доставка 490 ₽", "purpose": "оффер", "place": "центр, 70 % ширины", "enter": { "at": 4.2, "how": "проявляется", "duration": 0.4 }, "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
          { "id": "price-line", "what": "линия под ценой", "highlights": "price", "purpose": "подчёркивает цену", "place": "под ценой", "enter": { "at": 5, "how": "прорисовывается", "duration": 0.5 }, "exit": { "at": 9.6, "how": "растворяется", "duration": 0.3 } },
          { "id": "cta", "what": "призыв", "text": "Подобрать растение", "purpose": "призыв", "place": "низ по центру", "enter": { "at": 10.2, "how": "проявляется", "duration": 0.4 } },
          { "id": "site", "what": "адрес сайта", "text": "green.example.com", "role": "contact", "purpose": "контакт", "place": "под призывом", "enter": { "at": 10.4, "how": "проявляется", "duration": 0.4 } }
        ]
        """)!.AsArray();

    [Fact]
    public async Task RegistryWithMeaningfulElementsIsAccepted()
    {
        var planned = Valid();
        planned["elements"] = Registry();
        foreach (var beat in planned["storyboard"]!.AsArray())
            beat!.AsObject().Remove("elements");
        var chat = new FakeChatClient(planned.ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("price", result.Value!.Elements![3].Highlights);
    }

    [Fact]
    public async Task ScriptWordsAndTitlesAreNotMistakenForConditionsOrLines()
    {
        var script = Script with { Steps = [Script.Steps[0], Script.Steps[1] with { ScreenText = "От вас — только согласовать" }, Script.Steps[2]] };
        var planned = Valid();
        var registry = Registry();
        registry[0]!["what"] = "крупный заголовок; слово выделено отдельной строкой для подчёркивания";
        registry[2]!["text"] = "От вас — только согласовать";
        planned["elements"] = registry;
        planned["storyboard"]![1]!["frame"] = "заголовок «От вас — только согласовать», слово согласовать подчёркнуто";
        var chat = new FakeChatClient(planned.ToJsonString());
        var (stage, _) = Create(chat);

        var result = await stage.RunAsync(Facts, Brief, script, "9x16", "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task ScriptWordsMissingFromTheElementsAreANote()
    {
        var notes = await NotesAfter(d =>
        {
            var registry = Registry();
            registry[2]!["text"] = "Привоз 490 ₽";
            d["elements"] = registry;
        });

        Assert.Contains(notes, n => n.Contains("Доставка"));
    }

    [Fact]
    public void ShotListShowsEveryElementWithItsPurposePlaceAndTiming()
    {
        var planned = Valid();
        planned["elements"] = Registry();
        var direction = JsonSerializer.Deserialize<CreativeDirection>(planned.ToJsonString(), JsonSerializerOptions.Web)!;

        var list = DirectionStage.ShotList(direction, Script);

        Assert.Contains("5.0–9.6  #price-line  линия под ценой → #price — подчёркивает цену · под ценой · вход: прорисовывается 0.5 с · уход: растворяется 0.3 с", list);
        Assert.Contains("0.0–9.6  #leaf  жёлтый лист — показывает проблему и зеленеет с решением · центр, 60 % ширины · вход: стоит с первого кадра · 3.0 зеленеет · уход: растворяется 0.3 с", list);
        Assert.Contains("10.2–15.0  #cta  призыв «Подобрать растение»", list);
    }

    [Fact]
    public async Task SitePhotosReachTheArtDirector()
    {
        var chat = new FakeChatClient(Valid().ToJsonString());
        var (stage, _) = Create(chat);
        var facts = Facts with { Assets = [new SiteAsset("image-4", "image", "content", "images/4.jpg", "Карточки товаров на маркетплейсе", 336, 200, null) { Description = "Планшет с каталогом свитеров" }] };

        await stage.RunAsync(facts, Brief, Script, "9x16", "run-script", Model);

        var prompt = chat.Calls[0].Messages[0].Text!;
        Assert.Contains("image-4", prompt);
        Assert.Contains("Планшет с каталогом свитеров", prompt);
        Assert.Contains("336", prompt);
    }

    [Fact]
    public async Task BeatSheetPromptGetsDuration()
    {
        var chat = new FakeChatClient(Valid().ToJsonString());
        var (stage, _) = Create(chat);

        await stage.RunAsync(Facts, Brief, Script, "9x16", "run-script", Model, duration: 15);

        Assert.Contains("15 с", chat.Calls[0].Messages[0].Text!);
        Assert.Equal(DirectionStage.MaxOutputTokens, chat.Calls[0].Options!.MaxOutputTokens);
    }

    [Fact]
    public async Task FontsMustBeAvailable() =>
        Assert.Contains("/fonts/heading", await FixAfter(d => d["fonts"]!["heading"] = "Arial"));

    [Fact]
    public async Task MutedBrandAccentIsKept()
    {
        var direction = Valid();
        direction["palette"]!["accent"] = "#a18265";
        var chat = new FakeChatClient(direction.ToJsonString());
        var (stage, _) = Create(chat);
        var facts = Facts with { Colors = Facts.Colors with { Accent = "#A18265" } };

        var result = await stage.RunAsync(facts, Brief, Script, "9x16", "run-script", Model);

        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    [Fact]
    public async Task TextMustContrastWithBackground() =>
        Assert.Contains("/palette/text", await FixAfter(d => d["palette"]!["text"] = "#DDE5D9"));

    [Fact]
    public void SectionsReturnOnlyChosenDevices()
    {
        var direction = JsonSerializer.Deserialize<CreativeDirection>(Valid().ToJsonString(), JsonReply.Options)!;

        var sections = Creoteca.Render.Dictionaries.Vocabularies.Default.Devices.Catalog(direction.Devices.Select(d => d.Id));

        Assert.Contains("### carry", sections);
        Assert.Contains("### counter", sections);
        Assert.DoesNotContain("### tape", sections);
    }
}
