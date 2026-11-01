using System.Text.Json;
using System.Text.Json.Nodes;
using Creoteca.Render.Capture;

namespace Creoteca.Render.Tests;

public class TimelineTests
{
    const string VisibleScenes = """
        () => [...document.querySelectorAll('.scene')]
          .filter(s => getComputedStyle(s).visibility === 'visible' && +getComputedStyle(s).opacity > 0)
          .map(s => s.dataset.sceneId)
        """;

    const string Rect = """
        id => { const r = document.querySelector(`[data-element-id="${id}"]`).getBoundingClientRect(); return [r.x, r.y, r.width, r.height]; }
        """;

    internal static JsonObject Doc(params (double Base, double Min, double Max)[] durations)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")))!.AsObject();
        var template = doc["scenes"]![0]!;
        var scenes = new JsonArray();
        for (var i = 0; i < durations.Length; i++)
        {
            var scene = template.DeepClone().AsObject();
            scene["id"] = $"scene-{i + 1}";
            foreach (var (name, slot) in scene["slots"]!.AsObject())
                slot!["id"] = $"s{i + 1}-{name}";
            scene["duration"] = new JsonObject { ["base"] = durations[i].Base, ["min"] = durations[i].Min, ["max"] = durations[i].Max };
            scenes.Add(scene);
        }
        doc["scenes"] = scenes;
        return doc;
    }

    static Task<PlayerSession> Open(JsonObject doc, int duration, string format = "1x1") =>
        PlayerSession.OpenAsync(doc.ToJsonString(), Repo.Path("fixtures/scenes"), TestTargets.Get("vk", format, duration));

    static async Task<(string Id, double Start, double Duration)[]> Timeline(PlayerSession session)
    {
        var timeline = await session.EvaluateAsync<JsonElement>("() => window.__creoteca.timeline()");
        return timeline.EnumerateArray()
            .Select(s => (s.GetProperty("id").GetString()!, s.GetProperty("start").GetDouble(), s.GetProperty("duration").GetDouble()))
            .ToArray();
    }

    static async Task<string[]> Visible(PlayerSession session, double seconds)
    {
        await session.SeekAsync(seconds);
        return await session.EvaluateAsync<string[]>(VisibleScenes);
    }

    static async Task<double[]> RectAt(PlayerSession session, string elementId, double seconds)
    {
        await session.SeekAsync(seconds);
        return await session.EvaluateAsync<double[]>(Rect, elementId);
    }

    [Fact]
    public async Task KeepsBaseDurationsWhenTargetMatches()
    {
        await using var session = await Open(Doc((4, 3, 6), (5, 3, 12), (6, 3, 12)), 15);

        var timeline = await Timeline(session);

        Assert.Equal([4.0, 5.0, 6.0], timeline.Select(s => s.Duration));
        Assert.Equal([0.0, 4.0, 9.0], timeline.Select(s => s.Start));
    }

    [Fact]
    public async Task StretchesProportionallyWithinSceneRanges()
    {
        await using var session = await Open(Doc((4, 3, 6), (5, 3, 12), (6, 3, 12)), 30);

        var timeline = await Timeline(session);

        Assert.Equal([6.0, 12.0, 12.0], timeline.Select(s => Math.Round(s.Duration, 6)));
        Assert.Equal([0.0, 6.0, 18.0], timeline.Select(s => Math.Round(s.Start, 6)));
    }

    [Fact]
    public async Task CutShowsOnlyCurrentScene()
    {
        await using var session = await Open(Doc((5, 3, 12), (5, 3, 12), (5, 3, 12)), 15);

        Assert.Equal(["scene-1"], await Visible(session, 4.9));
        Assert.Equal(["scene-2"], await Visible(session, 5.0));
        Assert.Equal(["scene-3"], await Visible(session, 14.9));
    }

    [Fact]
    public async Task CrossfadeOverlapsNeighbourScenes()
    {
        var doc = Doc((5, 3, 12), (10, 3, 12));
        doc["scenes"]![1]!["transitionIn"] = new JsonObject { ["type"] = "crossfade", ["duration"] = 1.0 };
        await using var session = await Open(doc, 15);

        Assert.Equal(["scene-1", "scene-2"], await Visible(session, 5.5));
        var opacity = await session.EvaluateAsync<double>("() => +getComputedStyle(document.querySelector('[data-scene-id=\"scene-2\"]')).opacity");
        Assert.InRange(opacity, 0.3, 0.7);
        Assert.Equal(["scene-2"], await Visible(session, 6.1));
    }

    [Fact]
    public async Task CrossfadeHidesOutgoingTextBeforeMidpoint()
    {
        var doc = Doc((5, 3, 12), (10, 3, 12));
        doc["scenes"]![1]!["transitionIn"] = new JsonObject { ["type"] = "crossfade", ["duration"] = 1.0 };
        await using var session = await Open(doc, 15);
        const string opacity = "id => +getComputedStyle(document.querySelector(`[data-element-id=\"${id}\"]`)).opacity";

        await session.SeekAsync(4.9);
        var before = await session.EvaluateAsync<double>(opacity, "s1-headline");
        await session.SeekAsync(5.5);
        var middle = await session.EvaluateAsync<double>(opacity, "s1-headline");
        var logo = await session.EvaluateAsync<double>(opacity, "s1-logo");

        Assert.Equal(1, before);
        Assert.Equal(0, middle);
        Assert.Equal(1, logo);
    }

    [Fact]
    public async Task FlyToMovesElementFromPreviousScene()
    {
        var doc = Doc((5, 3, 12), (10, 3, 12));
        doc["scenes"]![1]!["slots"]!.AsObject().Remove("headline");
        doc["scenes"]![1]!["transitionIn"] = new JsonObject { ["type"] = "flyTo", ["fromElementId"] = "s1-logo", ["toElementId"] = "s2-logo", ["duration"] = 0.6 };
        await using var session = await Open(doc, 15);

        var from = await RectAt(session, "s1-logo", 4.5);
        var start = await RectAt(session, "s2-logo", 5.0);
        var end = await RectAt(session, "s2-logo", 6.0);

        Assert.All(from.Zip(start), p => Assert.InRange(p.Second, p.First - 2, p.First + 2));
        Assert.True(Math.Abs(end[1] - from[1]) > 20);
    }

    [Fact]
    public async Task FirstSceneTextIsVisibleOnFrameZero()
    {
        await using var session = await Open(Doc((5, 3, 12), (10, 3, 12)), 15);
        const string opacity = "id => +getComputedStyle(document.querySelector(`[data-element-id=\"${id}\"]`)).opacity";

        await session.SeekAsync(0);
        var firstHeadline = await session.EvaluateAsync<double>(opacity, "s1-headline");
        var firstLogo = await session.EvaluateAsync<double>(opacity, "s1-logo");
        Assert.Equal(1, firstLogo);
        var firstButton = await session.EvaluateAsync<double>(opacity, "s1-cta");
        await session.SeekAsync(5.0);
        var secondHeadline = await session.EvaluateAsync<double>(opacity, "s2-headline");

        Assert.Equal(1, firstHeadline);
        Assert.Equal(0, firstButton);
        Assert.Equal(0, secondHeadline);
    }

    [Fact]
    public async Task VerticalFrameMatchesReference()
    {
        await using var session = await PlayerSession.OpenAsync(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")), Repo.Path("fixtures/scenes"), TestTargets.Get("vk", "9x16", 15));

        FrameAssert.MatchesReference(await session.CaptureAsync(2.0), "logo-cta-9x16-2.0s.png");
    }
}
