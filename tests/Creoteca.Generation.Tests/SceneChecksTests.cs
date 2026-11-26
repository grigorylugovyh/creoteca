using System.Text.Json;
using System.Text.Json.Nodes;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Stages;
using Creoteca.Render.Dictionaries;
using Xunit;

namespace Creoteca.Generation.Tests;

public class SceneChecksTests
{
    static readonly string[] Script = ["s1", "s2", "s3", "s4", "s5", "s6", "s7", "s8"];
    static readonly HashSet<string> Short = ["s1", "s2", "s7", "s8"];

    static JsonNode Valid() => JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scene-plans/leaf.json")))!;

    static List<string> Errors(JsonNode plan, string[]? script = null, HashSet<string>? shortSteps = null) =>
        SceneChecks.Check(JsonSerializer.Deserialize<SceneDirection>(plan.ToJsonString(), JsonReply.Options)!, script ?? Script, shortSteps ?? Short, Vocabularies.Default);

    static List<string> After(Action<JsonNode> change, string[]? script = null, HashSet<string>? shortSteps = null)
    {
        var plan = Valid();
        change(plan);
        return Errors(plan, script, shortSteps);
    }

    static JsonNode Scene(JsonNode plan, int index) => plan["scenes"]![index]!;

    static JsonNode Element(JsonNode plan, string id) => plan["scenes"]!.AsArray().SelectMany(s => s!["elements"]!.AsArray()).First(e => (string)e!["id"]! == id)!;

    static void AddText(JsonNode plan, int scene, string id, string text, string role = "headline", double at = 0) =>
        Scene(plan, scene)["elements"]!.AsArray().Add(new JsonObject
        {
            ["id"] = id, ["what"] = "надпись", ["purpose"] = "смысл", ["text"] = text, ["role"] = role, ["font"] = "body", ["maxLines"] = 2, ["layer"] = 3,
            ["enter"] = new JsonObject { ["preset"] = "fade", ["at"] = at },
        });

    [Fact]
    public void ThirdTextOnScreenGoesBack() =>
        Assert.Contains(After(p => AddText(p, 4, "offer-note", "без предоплаты", at: 1)), e => e.StartsWith("/scenes/4") && e.Contains("3 texts"));

    [Fact]
    public void TooManyWordsOnScreenGoBack() =>
        Assert.Contains(After(p => Element(p, "offer-label")["text"] = "Онлайн-консультация с агрономом по фото ваших растений сегодня утром"), e => e.StartsWith("/scenes/4") && e.Contains("words"));

    [Fact]
    public void TextThatLeftDoesNotCount() =>
        Assert.Empty(After(p => AddText(p, 2, "proof-more", "и пересаживаем", at: 3.6)));

    [Fact]
    public void KickerGoesBack() =>
        Assert.Contains(After(p => Element(p, "promise-text")["role"] = "kicker"), e => e.StartsWith("/scenes/1/elements/1/role"));

    [Fact]
    public void PosterHasNoExplanations() =>
        Assert.Contains(After(p => AddText(p, 5, "poster-note", "Подберём уход для вашего офиса", "offer")), e => e.StartsWith("/scenes/5") && e.Contains("#poster-note"));

    [Fact]
    public void PriceAndItsConditionsCountAsOneText() =>
        Assert.Empty(After(p =>
        {
            AddText(p, 4, "offer-terms", "Проверка авто: первые 3 дня, далее 800 ₽ / 7 дней", "offer", 1);
            AddText(p, 5, "poster-terms", "Проверка авто: первые 3 дня, далее 800 ₽ / 7 дней", "offer");
        }));

    [Fact]
    public void PosterKeepsContactsBeyondTheLimit() =>
        Assert.Empty(After(p => AddText(p, 5, "poster-phone", "8 (800) 500-01-96", "contact")));

    [Fact]
    public void SamplePlanPasses() => Assert.Empty(Errors(Valid()));

    [Theory]
    [InlineData(".canvas { display: flex; background: linear-gradient(90deg, #073C33 0 42%, #FFF3E8 42%); }", ".canvas")]
    [InlineData(".safe { color: #073C33; }", ".safe")]
    [InlineData(".s1 { border: 2px solid #000; }", ".s1")]
    [InlineData("@container frame (aspect-ratio < 0.9) { .canvas { background-color: #FFF3E8; } }", ".canvas")]
    public void LayersOfTheFrameAreNotPainted(string css, string selector)
    {
        var errors = After(p => Scene(p, 0)["layout"] = Scene(p, 0)["layout"]!.GetValue<string>() + " " + css);

        var error = Assert.Single(errors);
        Assert.StartsWith("/scenes/0/layout", error);
        Assert.Contains(selector, error);
    }

    [Fact]
    public void ElementsAndLayersMayStillBeArranged() =>
        Assert.Empty(After(p => Scene(p, 0)["layout"] = Scene(p, 0)["layout"]!.GetValue<string>() + """ .canvas { display: flex; justify-content: flex-end; } [data-slot="hook-text"] { color: #FFF3E8; background: #073C33; } .s1 [data-slot="hook-leaf"] { width: 60cqw; }"""));

    [Fact]
    public void PlanWithoutScenesIsAnErrorNotACrash() =>
        Assert.Contains(Errors(JsonNode.Parse("""{ "metaphor": "x" }""")!), e => e.StartsWith("/scenes"));

    [Fact]
    public void SamplePlanIsFifteenAndThirtySeconds()
    {
        var plan = JsonSerializer.Deserialize<SceneDirection>(Valid().ToJsonString(), JsonReply.Options)!;

        Assert.Equal(15, SceneChecks.Scenes(plan, 15).Sum(s => s.Duration));
        Assert.Equal(30, SceneChecks.Scenes(plan, 30).Sum(s => s.Duration));
        Assert.Equal(["hook", "promise", "offer", "poster"], SceneChecks.Scenes(plan, 15).Select(s => s.Id));
    }

    public static TheoryData<string, string> Broken => new()
    {
        { "swap-hook", "/scenes/0/role" },
        { "poster-early", "/scenes/5/role" },
        { "long-hook", "/scenes/0/duration" },
        { "only30-hook", "/scenes/0/only30" },
        { "short-sum", "/scenes: " },
        { "step-gap", "/scenes/2/steps/1/start" },
        { "step-end", "/scenes/2/steps/1/end" },
        { "unknown-step", "/scenes/0/steps/0/stepId" },
        { "duplicate-id", "/scenes/1/elements/0/id" },
        { "two-kinds", "/scenes/0/elements/2: " },
        { "no-kind", "/scenes/0/elements/2: " },
        { "unknown-graphic", "/scenes/1/elements/0/graphic" },
        { "unknown-state", "/scenes/0/elements/1/states/0/state" },
        { "unknown-start-state", "/scenes/0/elements/1/state" },
        { "unknown-enter", "/scenes/0/elements/2/enter/preset" },
        { "bad-param", "/scenes/1/elements/1/enter/params/direction" },
        { "unknown-effect", "/scenes/0/elements/0/effects/0/preset" },
        { "first-transition", "/scenes/0/transitionIn" },
        { "unknown-transition", "/scenes/1/transitionIn/preset" },
        { "step-transition", "/scenes/1/transitionIn/preset" },
        { "bad-transition-param", "/scenes/4/transitionIn/params/x" },
        { "late-exit", "/scenes/2/elements/0/exit/at" },
        { "exit-before-enter", "/scenes/2/elements/0/exit/at" },
        { "two-heroes", "/graphics" },
        { "many-supports", "/graphics" },
        { "no-hero", "/graphics" },
    };

    static void Break(JsonNode plan, string how)
    {
        var scenes = plan["scenes"]!.AsArray();
        switch (how)
        {
            case "swap-hook":
                var hook = scenes[0]!; scenes.RemoveAt(0); scenes.Insert(1, hook); break;
            case "poster-early":
                Scene(plan, 5)["role"] = "body"; Scene(plan, 4)["role"] = "poster"; break;
            case "long-hook":
                Scene(plan, 0)["duration"] = 3.5; Scene(plan, 0)["steps"]![0]!["end"] = 3.5; Scene(plan, 1)["duration"] = 3; Scene(plan, 1)["steps"]![0]!["end"] = 3; break;
            case "only30-hook":
                Scene(plan, 0)["only30"] = true; break;
            case "short-sum":
                Scene(plan, 4)["duration"] = 5; Scene(plan, 4)["steps"]![0]!["end"] = 5; break;
            case "step-gap":
                Scene(plan, 2)["steps"]![1]!["start"] = 3.6; break;
            case "step-end":
                Scene(plan, 2)["steps"]![1]!["end"] = 7; break;
            case "unknown-step":
                Scene(plan, 0)["steps"]![0]!["stepId"] = "s9"; break;
            case "duplicate-id":
                Scene(plan, 1)["elements"]![0]!["id"] = "hook-leaf"; break;
            case "two-kinds":
                Scene(plan, 0)["elements"]![2]!["graphic"] = "leaf"; break;
            case "no-kind":
                Scene(plan, 0)["elements"]![2]!.AsObject().Remove("text"); break;
            case "unknown-graphic":
                Scene(plan, 1)["elements"]![0]!["graphic"] = "flower"; break;
            case "unknown-state":
                Scene(plan, 0)["elements"]![1]!["states"]![0]!["state"] = "dry"; break;
            case "unknown-start-state":
                Scene(plan, 0)["elements"]![1]!["state"] = "dry"; break;
            case "unknown-enter":
                Scene(plan, 0)["elements"]![2]!["enter"]!["preset"] = "warp"; break;
            case "bad-param":
                Scene(plan, 1)["elements"]![1]!["enter"]!["params"]!["direction"] = "diagonal"; break;
            case "unknown-effect":
                Scene(plan, 0)["elements"]![0]!["effects"]![0]!["preset"] = "shake"; break;
            case "first-transition":
                Scene(plan, 0)["transitionIn"] = new JsonObject { ["preset"] = "crossfade" }; break;
            case "unknown-transition":
                Scene(plan, 1)["transitionIn"]!["preset"] = "glitch"; break;
            case "step-transition":
                Scene(plan, 1)["transitionIn"]!["preset"] = "carry"; break;
            case "bad-transition-param":
                Scene(plan, 4)["transitionIn"]!["params"] = new JsonObject { ["x"] = 2 }; break;
            case "late-exit":
                Scene(plan, 2)["elements"]![0]!["exit"]!["at"] = 9; break;
            case "exit-before-enter":
                Scene(plan, 2)["elements"]![0]!["exit"]!["at"] = 0.1; break;
            case "two-heroes":
                plan["graphics"]!["check"]!["role"] = "hero"; break;
            case "many-supports":
                foreach (var name in new[] { "a", "b", "c" })
                    plan["graphics"]![name] = new JsonObject { ["role"] = "support", ["what"] = name, ["states"] = new JsonObject { ["on"] = "on" } };
                break;
            case "no-hero":
                plan["graphics"]!["leaf"]!["role"] = "support"; break;
        }
    }

    [Theory]
    [MemberData(nameof(Broken))]
    public void BrokenPlanIsCaughtWithAPath(string how, string path)
    {
        var errors = After(plan => Break(plan, how));

        Assert.Contains(errors, e => e.StartsWith(path));
    }

    [Fact]
    public void EveryScriptStepIsInSomeScene() =>
        Assert.Contains(Errors(Valid(), [.. Script, "s9"]), e => e.StartsWith("/scenes: ") && e.Contains("s9"));

    [Fact]
    public void FifteenSecondStepIsNotInAThirtyOnlyScene() =>
        Assert.Contains(Errors(Valid(), shortSteps: [.. Short, "s3"]), e => e.StartsWith("/scenes/2/steps/0/stepId") && e.Contains("s3"));

    [Fact]
    public async Task SamplePlanMatchesTheSchema()
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(Schemas.Load("direction-scenes-v1").GetRawText());

        Assert.Empty(schema.Validate(Valid().ToJsonString()));
    }

    [Fact]
    public void EveryCheckHasARule()
    {
        var source = File.ReadAllText(Repo.Path("src/Creoteca.Generation/Stages/SceneChecks.cs"));
        var codes = System.Text.RegularExpressions.Regex.Matches(source, @"Fail\(""([a-z.]+)""").Select(m => m.Groups[1].Value).ToHashSet();

        Assert.True(codes.Count >= 8, string.Join(", ", codes));
        foreach (var code in codes)
            Assert.Single(SceneChecks.Rules, r => r.Code == code);
    }
}
