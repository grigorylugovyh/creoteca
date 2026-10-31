using System.Text.Json.Nodes;
using Creoteca.Render.Validation;

namespace Creoteca.Render.Tests;

public class BlockValidationTests
{
    static JsonNode Fixture() => JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/blocks.json")))!;

    static IReadOnlyList<ValidationError> Validate(JsonNode doc) => SceneValidator.Validate(doc.ToJsonString());

    static JsonNode Scene(JsonNode doc, string id) => doc["scenes"]!.AsArray().Single(s => (string)s!["id"]! == id)!;

    static int Index(JsonNode doc, string id) => doc["scenes"]!.AsArray().Select((s, i) => (s, i)).Single(p => (string)p.s!["id"]! == id).i;

    [Fact]
    public void BlocksFixtureIsValid()
    {
        Assert.Empty(Validate(Fixture()));
    }

    [Fact]
    public void ListHasTooManyItems()
    {
        var doc = Fixture();
        var items = Scene(doc, "list")["slots"]!["items"]!["items"]!.AsArray();
        for (var i = 5; i <= 6; i++)
            items.Add(new JsonObject { ["id"] = $"list-item-{i}", ["text"] = "Ещё пункт" });

        var error = Assert.Single(Validate(doc));
        Assert.Equal("slot.items", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "list")}/slots/items", error.Path);
    }

    [Fact]
    public void ListItemTextTooLong()
    {
        var doc = Fixture();
        Scene(doc, "list")["slots"]!["items"]!["items"]![0]!["text"] = new string('а', 41);

        var error = Assert.Single(Validate(doc));
        Assert.Equal("text.tooLong", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "list")}/slots/items/items/0/text", error.Path);
    }

    [Fact]
    public void UnknownIcon()
    {
        var doc = Fixture();
        Scene(doc, "list")["slots"]!["items"]!["items"]![1]!["icon"] = "unicorn";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("icon.unknown", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "list")}/slots/items/items/1/icon", error.Path);
    }

    [Fact]
    public void DuplicateListItemId()
    {
        var doc = Fixture();
        Scene(doc, "list")["slots"]!["items"]!["items"]![1]!["id"] = "list-item-1";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("id.duplicate", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "list")}/slots/items/items/1/id", error.Path);
    }

    [Fact]
    public void FreeformRequiresLayers()
    {
        var doc = Fixture();
        Scene(doc, "freeform").AsObject().Remove("layers");

        var error = Assert.Single(Validate(doc));
        Assert.Equal("layers.required", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "freeform")}", error.Path);
    }

    [Fact]
    public void LayersOnlyForFreeform()
    {
        var doc = Fixture();
        Scene(doc, "big-text")["layers"] = new JsonArray();

        var error = Assert.Single(Validate(doc));
        Assert.Equal("layers.unexpected", error.Code);
        Assert.Equal("/scenes/0/layers", error.Path);
    }

    [Fact]
    public void LayerOutsideFrame()
    {
        var doc = Fixture();
        Scene(doc, "freeform")["layers"]![0]!["x"] = 0.8;

        var error = Assert.Single(Validate(doc));
        Assert.Equal("layer.bounds", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "freeform")}/layers/0", error.Path);
    }

    [Fact]
    public void LayerTextTooLong()
    {
        var doc = Fixture();
        Scene(doc, "freeform")["layers"]![2]!["text"] = new string('а', 81);

        var error = Assert.Single(Validate(doc));
        Assert.Equal("text.tooLong", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "freeform")}/layers/2/text", error.Path);
    }

    [Fact]
    public void ImageLayerAssetMustExist()
    {
        var doc = Fixture();
        Scene(doc, "freeform")["layers"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "freeform-photo", ["kind"] = "image", ["asset"] = "nope",
            ["x"] = 0, ["y"] = 0, ["width"] = 0.3, ["height"] = 0.3, ["animations"] = new JsonArray(),
        });

        var error = Assert.Single(Validate(doc));
        Assert.Equal("asset.missing", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "freeform")}/layers/4/asset", error.Path);
    }

    [Fact]
    public void VideoAssetNeedsMetadata()
    {
        var doc = Fixture();
        var assets = doc["assets"]!.AsArray();
        var index = assets.Select((a, i) => (a, i)).Single(p => (string)p.a!["id"]! == "clip").i;
        assets[index]!.AsObject().Remove("video");

        var error = Assert.Single(Validate(doc));
        Assert.Equal("asset.video", error.Code);
        Assert.Equal($"/assets/{index}", error.Path);
    }

    [Fact]
    public void VideoFragmentMustFitDuration()
    {
        var doc = Fixture();
        var assets = doc["assets"]!.AsArray();
        var index = assets.Select((a, i) => (a, i)).Single(p => (string)p.a!["id"]! == "clip").i;
        assets[index]!["video"]!["end"] = 5;

        var error = Assert.Single(Validate(doc));
        Assert.Equal("asset.video", error.Code);
        Assert.Equal($"/assets/{index}/video", error.Path);
    }

    [Fact]
    public void SlotAssetKindMustMatch()
    {
        var doc = Fixture();
        Scene(doc, "video")["slots"]!["video"]!["asset"] = "photo";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("asset.kind", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "video")}/slots/video/asset", error.Path);
    }

    [Fact]
    public void GalleryItemsMustBeImages()
    {
        var doc = Fixture();
        Scene(doc, "gallery")["slots"]!["images"]!["items"]![1]!["asset"] = "clip";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("asset.kind", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "gallery")}/slots/images/items/1/asset", error.Path);
    }

    [Fact]
    public void GalleryNeedsAtLeastTwoImages()
    {
        var doc = Fixture();
        var items = Scene(doc, "gallery")["slots"]!["images"]!["items"]!.AsArray();
        items.RemoveAt(2);
        items.RemoveAt(1);

        var error = Assert.Single(Validate(doc));
        Assert.Equal("slot.items", error.Code);
    }

    [Fact]
    public void UnknownPresetIsSchemaError()
    {
        var doc = Fixture();
        Scene(doc, "freeform")["layers"]![0]!["animations"]![0]!["preset"] = "explode";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("schema", error.Code);
        Assert.Equal($"/scenes/{Index(doc, "freeform")}/layers/0/animations/0/preset", error.Path);
    }
}
