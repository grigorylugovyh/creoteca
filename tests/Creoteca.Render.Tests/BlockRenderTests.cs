using System.Text.Json.Nodes;
using Creoteca.Render.Capture;

namespace Creoteca.Render.Tests;

public class BlockRenderTests
{
    const string ElementSizes = """
        () => Object.fromEntries([...document.querySelectorAll('[data-element-id]')]
          .map(e => { const r = e.getBoundingClientRect(); return [e.dataset.elementId, Math.min(r.width, r.height)]; }))
        """;

    const string Style = """
        ([id, property]) => getComputedStyle(document.querySelector(`[data-element-id="${id}"]`)).getPropertyValue(property)
        """;

    static JsonObject SingleScene(string sceneId)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/blocks.json")))!.AsObject();
        var scene = doc["scenes"]!.AsArray().Single(s => (string)s!["id"]! == sceneId)!.DeepClone().AsObject();
        scene["duration"] = new JsonObject { ["base"] = 5, ["min"] = 2, ["max"] = 15 };
        scene["transitionIn"] = new JsonObject { ["type"] = "cut" };
        doc["scenes"] = new JsonArray(scene);
        return doc;
    }

    static Task<PlayerSession> Open(JsonObject doc, string platform = "yandex-direct", string format = "1x1") =>
        PlayerSession.OpenAsync(doc.ToJsonString(), Repo.Path("fixtures/scenes"), TestTargets.Get(platform, format, 15));

    static async Task<double> StyleNumber(PlayerSession session, string id, string property) =>
        double.Parse((await session.EvaluateAsync<string>(Style, new[] { id, property })).Trim().TrimEnd('%'), System.Globalization.CultureInfo.InvariantCulture);

    static async Task<double> Pixels(PlayerSession session, string id, string property) =>
        double.Parse((await session.EvaluateAsync<string>(Style, new[] { id, property })).Trim().Replace("px", ""), System.Globalization.CultureInfo.InvariantCulture);

    public static TheoryData<string, string> OptionalSlots => new()
    {
        { "big-text", "subline" },
        { "number", "caption" },
        { "quote", "author" },
        { "list", "title" },
        { "compare", "leftText" },
        { "compare", "rightText" },
        { "photo", "caption" },
        { "illustration", "caption" },
        { "gallery", "caption" },
        { "video", "caption" },
        { "cta", "headline" },
    };

    [Theory]
    [MemberData(nameof(OptionalSlots))]
    public async Task BlockRendersWithoutOptionalSlot(string sceneId, string slot)
    {
        var doc = SingleScene(sceneId);
        var scene = doc["scenes"]![0]!;
        var removedId = (string)scene["slots"]![slot]!["id"]!;
        scene["slots"]!.AsObject().Remove(slot);
        await using var session = await Open(doc);

        await session.SeekAsync(4.0);
        var sizes = await session.EvaluateAsync<Dictionary<string, double>>(ElementSizes);

        Assert.DoesNotContain(removedId, sizes.Keys);
        Assert.NotEmpty(sizes);
        Assert.All(sizes, s => Assert.True(s.Value > 10, $"{s.Key} is {s.Value}px"));
    }

    [Theory]
    [InlineData("photo", "photo-caption", "1x1")]
    [InlineData("photo", "photo-caption", "9x16")]
    [InlineData("gallery", "gallery-caption", "9x16")]
    [InlineData("video", "video-caption", "9x16")]
    public async Task MediaCaptionIsAsLargeAsIllustrationCaption(string sceneId, string captionId, string format)
    {
        await using var media = await Open(SingleScene(sceneId), "vk", format);
        await using var illustration = await Open(SingleScene("illustration"), "vk", format);

        var mediaSize = await Pixels(media, captionId, "font-size");
        var illustrationSize = await Pixels(illustration, "illustration-caption", "font-size");

        Assert.Equal(illustrationSize, mediaSize, 0.5);
    }

    [Fact]
    public async Task ListItemsRenderWithoutIcons()
    {
        var doc = SingleScene("list");
        foreach (var item in doc["scenes"]![0]!["slots"]!["items"]!["items"]!.AsArray())
            item!.AsObject().Remove("icon");
        await using var session = await Open(doc);

        await session.SeekAsync(4.0);
        var sizes = await session.EvaluateAsync<Dictionary<string, double>>(ElementSizes);

        Assert.Contains("list-item-4", sizes.Keys);
        Assert.All(sizes, s => Assert.True(s.Value > 10, $"{s.Key} is {s.Value}px"));
    }

    public static TheoryData<string, string, string> Frames()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var scene in new[] { "big-text", "number", "quote", "list", "compare", "photo", "illustration", "freeform", "gallery", "video", "cta" })
        {
            data.Add(scene, "yandex-direct", "1x1");
            data.Add(scene, "vk", "9x16");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Frames))]
    public async Task BlockFrameMatchesReference(string sceneId, string platform, string format)
    {
        await using var session = await Open(SingleScene(sceneId), platform, format);

        FrameAssert.MatchesReference(await session.CaptureAsync(3.0), $"block-{sceneId}-{format}-3.0s.png");
    }

    [Fact]
    public async Task StaggerRevealsListItemsInOrder()
    {
        await using var session = await Open(SingleScene("list"));

        await session.SeekAsync(0.6);
        var first = await StyleNumber(session, "list-item-1", "opacity");
        var last = await StyleNumber(session, "list-item-4", "opacity");
        await session.SeekAsync(3.0);
        var lastLater = await StyleNumber(session, "list-item-4", "opacity");

        Assert.True(first > last, $"first {first}, last {last}");
        Assert.Equal(1, lastLater);
    }

    [Fact]
    public async Task SwayRotatesAndReturns()
    {
        await using var session = await Open(SingleScene("freeform"));

        await session.SeekAsync(1.1);
        var during = await session.EvaluateAsync<string>(Style, new[] { "freeform-circle", "transform" });
        await session.SeekAsync(4.0);
        var after = await session.EvaluateAsync<string>(Style, new[] { "freeform-circle", "transform" });

        Assert.NotEqual("none", during);
        Assert.NotEqual("matrix(1, 0, 0, 1, 0, 0)", during);
        Assert.Contains(after, new[] { "none", "matrix(1, 0, 0, 1, 0, 0)" });
    }

    [Fact]
    public async Task ColorSweepMovesFromEdgesToCenter()
    {
        await using var session = await Open(SingleScene("freeform"));

        await session.SeekAsync(1.0);
        var before = await StyleNumber(session, "freeform-title", "--sweep");
        await session.SeekAsync(1.6);
        var during = await StyleNumber(session, "freeform-title", "--sweep");
        await session.SeekAsync(2.5);
        var after = await StyleNumber(session, "freeform-title", "--sweep");

        Assert.Equal(0, before);
        Assert.InRange(during, 1, 49);
        Assert.Equal(50, after);
    }

    [Fact]
    public async Task FadeOutHidesLayerWithoutBreakingFadeIn()
    {
        await using var session = await Open(SingleScene("freeform"));

        await session.SeekAsync(0.3);
        var beforeIn = await StyleNumber(session, "freeform-note", "opacity");
        await session.SeekAsync(1.5);
        var shown = await StyleNumber(session, "freeform-note", "opacity");
        await session.SeekAsync(3.0);
        var hidden = await StyleNumber(session, "freeform-note", "opacity");

        Assert.Equal(0, beforeIn);
        Assert.Equal(1, shown);
        Assert.Equal(0, hidden);
    }
}
