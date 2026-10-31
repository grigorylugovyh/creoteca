using System.Text.Json.Nodes;
using Creoteca.Render.Capture;
using Creoteca.Render.Validation;

namespace Creoteca.Render.Tests;

public class LayoutValidatorTests
{
    static JsonObject Blocks() => JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/blocks.json")))!.AsObject();

    static JsonObject OverflowingList()
    {
        var doc = Blocks();
        var scene = doc["scenes"]!.AsArray().Single(s => (string)s!["id"]! == "list")!.DeepClone().AsObject();
        var items = new JsonArray();
        for (var k = 1; k <= 5; k++)
            items.Add(new JsonObject { ["id"] = $"long-{k}", ["text"] = "Очень длинный пункт про преимущества сервиса"[..40], ["icon"] = "check" });
        scene["slots"]!["items"]!["items"] = items;
        scene["duration"] = new JsonObject { ["base"] = 5, ["min"] = 2, ["max"] = 15 };
        scene["transitionIn"] = new JsonObject { ["type"] = "cut" };
        doc["scenes"] = new JsonArray(scene);
        return doc;
    }

    static async Task<IReadOnlyList<ValidationError>> Check(JsonObject doc, string platform, string format)
    {
        var json = doc.ToJsonString();
        await using var session = await PlayerSession.OpenAsync(json, Repo.Path("fixtures/scenes"), TestTargets.Get(platform, format, 15));
        return await LayoutValidator.ValidateAsync(session, json);
    }

    [Theory]
    [InlineData("yandex-direct", "1x1")]
    [InlineData("yandex-direct", "9x16")]
    [InlineData("vk", "1x1")]
    [InlineData("vk", "9x16")]
    public async Task BlocksFixtureStaysInsideSafeZones(string platform, string format)
    {
        Assert.Empty(await Check(Blocks(), platform, format));
    }

    [Fact]
    public async Task OverflowingTextIsReportedWithElementPath()
    {
        var errors = await Check(OverflowingList(), "vk", "1x1");

        Assert.NotEmpty(errors);
        Assert.All(errors, e => Assert.Equal("safeZone.violation", e.Code));
        Assert.Contains(errors, e => e.Path == "/scenes/0/slots/items/items/4");
        Assert.Contains("vk 1x1", errors[0].Message);
    }

    [Fact]
    public async Task RendererRefusesLayoutOutsideSafeZone()
    {
        var target = TestTargets.Get("vk", "1x1", 15);
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", target.FileName);
        var doc = OverflowingList();
        doc["targets"]!["durations"] = new JsonArray(15);

        var error = await Assert.ThrowsAsync<InvalidDocumentException>(() =>
            SceneRenderer.RenderAsync(doc.ToJsonString(), Repo.Path("fixtures/scenes"), target, output));

        Assert.Contains(error.Errors, e => e.Code == "safeZone.violation");
        Assert.False(File.Exists(output));
    }
}
