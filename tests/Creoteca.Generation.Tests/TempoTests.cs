using System.Text.Json;
using System.Text.Json.Nodes;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Stages;
using Creoteca.Render.Dictionaries;
using Xunit;

namespace Creoteca.Generation.Tests;

public class TempoTests
{
    static JsonNode Node(string file) => JsonNode.Parse(File.ReadAllText(Repo.Path(file)))!;

    static SceneDirection Plan(JsonNode node) => JsonSerializer.Deserialize<SceneDirection>(node.ToJsonString(), JsonReply.Options)!;

    static JsonNode Beats() => Node("fixtures/scene-plans/leaf-beats.json");

    static TimedPlan Apply(JsonNode node) => Tempo.Apply(Plan(node), Vocabularies.Default);

    static TimedPlan After(Action<JsonNode> change)
    {
        var node = Beats();
        change(node);
        return Apply(node);
    }

    static JsonNode SceneNode(JsonNode plan, string id) => plan["scenes"]!.AsArray().First(s => s!["id"]!.GetValue<string>() == id)!;

    static JsonNode ElementNode(JsonNode plan, string id) => plan["scenes"]!.AsArray().SelectMany(s => s!["elements"]!.AsArray()).First(e => e!["id"]!.GetValue<string>() == id)!;

    static DirectedScene Scene(SceneDirection plan, string id) => plan.Scenes.First(s => s.Id == id);

    static SceneElement Element(SceneDirection plan, string id) => plan.Scenes.SelectMany(s => s.Elements).First(e => e.Id == id);

    [Fact]
    public void VersionsLastExactlyFifteenAndThirtySeconds()
    {
        var timed = Apply(Beats());

        Assert.Empty(timed.Errors);
        Assert.Equal(15, SceneChecks.Scenes(timed.Plan, 15).Sum(s => s.Duration), 3);
        Assert.Equal(30, SceneChecks.Scenes(timed.Plan, 30).Sum(s => s.Duration), 3);
        Assert.InRange(Scene(timed.Plan, "hook").Duration, 2, 3);
    }

    [Fact]
    public void TimedPlanPassesTheChecks()
    {
        var plan = Apply(Beats()).Plan;

        Assert.Empty(SceneChecks.Check(plan, ["s1", "s2", "s3", "s4", "s5", "s6", "s7", "s8"], new HashSet<string> { "s1", "s2", "s7", "s8" }, Vocabularies.Default));
    }

    [Fact]
    public void TextOfTheNextSceneEntersAtTheSpliceAndTheLastTextLeavesJustBefore()
    {
        var plan = Apply(Beats()).Plan;
        var hook = Scene(plan, "hook");
        var leaves = Element(plan, "hook-text").Exit!;

        Assert.Equal(0, Element(plan, "promise-text").Enter!.At, 3);
        Assert.Equal(hook.Duration - Tempo.TextFade, leaves.At, 3);
        Assert.Equal(Tempo.TextFade, leaves.Duration!.Value, 3);
        Assert.Null(Element(plan, "poster-site").Exit);
    }

    [Fact]
    public void EachBeatGivesItsTextTimeToBeRead()
    {
        var plan = Apply(Beats()).Plan;
        var diagnosis = Element(plan, "proof-diagnosis");
        var guide = Element(plan, "proof-guide");
        var entered = diagnosis.Enter!.At + Vocabularies.Default.Enter.Find("slideUp")!.Duration!.Value;
        var fade = diagnosis.Exit!.Duration ?? Vocabularies.Default.Enter.Find("fade")!.Duration!.Value;

        Assert.True(diagnosis.Exit.At - entered >= 5 / 3.0 - 0.01, $"read for {diagnosis.Exit.At - entered} s");
        Assert.True(diagnosis.Exit.At + fade <= guide.Enter!.At + 0.001);
    }

    [Fact]
    public void TextEntersNoLongerThanAQuickMove()
    {
        var timed = After(p => ElementNode(p, "offer-label")["enter"]!["duration"] = 1.3);

        Assert.Equal(Tempo.TextMove, Element(timed.Plan, "offer-label").Enter!.Duration!.Value, 3);
        Assert.Contains(timed.Notes, n => n.Contains("#offer-label"));
    }

    [Fact]
    public void StepsAndStateChangesStartOnTheirBeats()
    {
        var plan = Apply(Beats()).Plan;
        var proof = Scene(plan, "proof");

        Assert.Equal(0, proof.Steps[0].Start);
        Assert.Equal(proof.Steps[1].Start, proof.Steps[0].End);
        Assert.Equal(proof.Duration, proof.Steps[1].End);
        Assert.Equal(Element(plan, "proof-guide").Enter!.At, proof.Steps[1].Start, 3);
        Assert.Equal(proof.Steps[1].Start, Element(plan, "proof-check").States![0].At, 3);
        Assert.True(Element(plan, "hook-leaf").States![0].At > Element(plan, "hook-text").Enter!.At);
    }

    [Fact]
    public void EffectsLastToTheEndOfTheirScene()
    {
        var plan = Apply(Beats()).Plan;
        var parallax = Element(plan, "team-photo").Effects![0];

        Assert.Equal(0, parallax.At);
        Assert.Equal(Scene(plan, "team").Duration, parallax.Duration!.Value, 3);
    }

    [Fact]
    public void TooMuchTextForFifteenSecondsIsSentBack()
    {
        var timed = After(p => ElementNode(p, "promise-text")["text"] = string.Join(" ", Enumerable.Repeat("слово", 40)));

        Assert.Contains(timed.Errors, e => e.Contains("15 s"));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(20)]
    public void PosterHoldsItsLastBeatForTheFinale(int words)
    {
        var timed = After(p => ElementNode(p, "promise-text")["text"] = string.Join(" ", Enumerable.Repeat("слово", words)));
        if (timed.Errors.Count > 0)
            return;

        var poster = Scene(timed.Plan, "poster");
        Assert.True(poster.Duration - poster.BeatTimes![^1] >= 2, $"{poster.Duration} s, last beat at {poster.BeatTimes[^1]} s");
    }

    [Fact]
    public void OneShotEffectKeepsItsOwnLengthWhileTheCameraRunsToTheEnd()
    {
        var timed = After(p => ElementNode(p, "promise-text")["effects"] = JsonNode.Parse("""[{ "preset": "colorSweep", "beat": 0 }, { "preset": "sway", "beat": 0 }]"""));
        var effects = Element(timed.Plan, "promise-text").Effects!;

        Assert.Equal(0.8, effects[0].Duration!.Value, 3);
        Assert.Equal(Scene(timed.Plan, "promise").Duration, effects[1].Duration!.Value, 3);
    }

    [Fact]
    public void OneSceneForTheWholeSecondHalfIsSentBack()
    {
        var timed = After(p => p["scenes"]!.AsArray().Remove(SceneNode(p, "team")));

        Assert.Contains(timed.Errors, e => e.Contains("/scenes/2") && e.Contains("8 s"));
    }

    [Fact]
    public void StateChangesOnBeatsWithoutTextDoNotOverlap()
    {
        var timed = After(p => ElementNode(p, "promise-leaf")["states"] = JsonNode.Parse("""[{ "state": "tired", "beat": 1 }, { "state": "green", "beat": 2 }, { "state": "tired", "beat": 3 }]"""));

        Assert.Empty(timed.Errors);
        Assert.DoesNotContain(SceneChecks.Check(timed.Plan, ["s1", "s2", "s3", "s4", "s5", "s6", "s7", "s8"], new HashSet<string> { "s1", "s2", "s7", "s8" }, Vocabularies.Default), e => e.Contains("states"));
    }

    [Fact]
    public void HookThatDoesNotFitInThreeSecondsIsSentBack()
    {
        var timed = After(p => ElementNode(p, "hook-text")["text"] = string.Join(" ", Enumerable.Repeat("слово", 12)));

        Assert.Contains(timed.Errors, e => e.StartsWith("/scenes/0") && e.Contains("3 s"));
    }

    [Fact]
    public void ThirtySecondVersionNeedsOnly30Scenes()
    {
        var timed = After(p =>
        {
            foreach (var scene in p["scenes"]!.AsArray())
                scene!.AsObject().Remove("only30");
        });

        Assert.Contains(timed.Errors, e => e.Contains("only30"));
    }

    [Fact]
    public void AVideoOnlyFor15SecondsNeedsNoOnly30Scenes()
    {
        var node = Beats();
        var scenes = node["scenes"]!.AsArray();
        foreach (var scene in scenes.Where(s => s!["only30"]?.GetValue<bool>() == true).ToList())
            scenes.Remove(scene);
        node["only15"] = true;

        var timed = Apply(node);
        var steps = timed.Plan.Scenes.SelectMany(s => s.Steps).Select(s => s.StepId).ToList();

        Assert.Empty(timed.Errors);
        Assert.Equal(15, timed.Plan.Scenes.Sum(s => s.Duration), 2);
        Assert.DoesNotContain(SceneChecks.Check(timed.Plan, steps, steps.ToHashSet(), Vocabularies.Default), e => e.Contains("scenes.duration") || e.Contains("30 s"));
        Assert.Equal([15], SceneChecks.Durations(timed.Plan));
    }

    [Fact]
    public void RisingTempoShortensBodyScenesTowardTheOffer()
    {
        var even = Apply(Beats()).Plan;
        var rising = After(p => p["tempo"] = "rising").Plan;

        Assert.True(Scene(rising, "promise").Duration - Scene(rising, "offer").Duration > Scene(even, "promise").Duration - Scene(even, "offer").Duration);
    }

    [Fact]
    public void HitPauseHoldsThePeakSceneLonger()
    {
        var plan = After(p =>
        {
            p["tempo"] = "hit-pause";
            SceneNode(p, "proof")["peak"] = true;
        }).Plan;

        Assert.True(Scene(plan, "proof").Duration > Scene(plan, "team").Duration + 1);
    }

    [Fact]
    public void LongHoldGivesItsBeatMoreTime()
    {
        var normal = Apply(Beats()).Plan;
        var held = After(p => SceneNode(p, "offer")["holds"] = new JsonObject { ["1"] = "long" }).Plan;

        double Second(SceneDirection plan) => Scene(plan, "offer").Duration - Element(plan, "offer-label").Enter!.At;
        Assert.True(Second(held) > Second(normal) + 0.05, $"{Second(held)} vs {Second(normal)}");
    }

    [Fact]
    public void TimingTwiceGivesTheSameTimes()
    {
        var once = Apply(Beats()).Plan;
        var twice = Tempo.Apply(once, Vocabularies.Default).Plan;

        Assert.Equal(JsonSerializer.Serialize(once), JsonSerializer.Serialize(twice));
    }

    [Fact]
    public void PlanInSecondsIsReadAsBeats()
    {
        var timed = Apply(Node("fixtures/scene-plans/leaf.json"));
        var plan = timed.Plan;

        Assert.Empty(timed.Errors);
        Assert.Equal(15, SceneChecks.Scenes(plan, 15).Sum(s => s.Duration), 3);
        Assert.Equal(30, SceneChecks.Scenes(plan, 30).Sum(s => s.Duration), 3);
        Assert.Equal(1, Element(plan, "proof-guide").Enter!.Beat);
        Assert.Equal(1, Element(plan, "proof-diagnosis").Exit!.Beat);
        Assert.Equal(1, Element(plan, "offer-label").Enter!.Beat);
        Assert.Equal(JsonSerializer.Serialize(plan), JsonSerializer.Serialize(Tempo.Apply(plan, Vocabularies.Default).Plan));
    }

    [Fact]
    public void TempoProfilesKeepNeighbourScenesWithinTheRatio()
    {
        foreach (var variant in Vocabularies.Default.Axes["tempo"].Entries)
        {
            var weights = new[] { "first", "last", "peak" }.Select(k => variant.Params[k].Default.GetDouble()).ToList();
            Assert.True(weights.Max() / weights.Min() <= Tempo.MaxRatio + 1e-9, variant.Id);
        }
    }

    [Fact]
    public async Task PlanInBeatsMatchesTheSchema()
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(Schemas.Load("direction-scenes-v2").GetRawText());

        Assert.Empty(schema.Validate(Beats().ToJsonString()));
    }

    [Fact]
    public void EveryTimingErrorHasARule()
    {
        var source = File.ReadAllText(Repo.Path("src/Creoteca.Generation/Stages/Tempo.cs"));
        var codes = System.Text.RegularExpressions.Regex.Matches(source, @"Fail\(""([a-z.]+)""").Select(m => m.Groups[1].Value).ToHashSet();

        Assert.Equal(4, codes.Count);
        foreach (var code in codes)
            Assert.Single(SceneChecks.Rules, r => r.Code == code);
    }
}
