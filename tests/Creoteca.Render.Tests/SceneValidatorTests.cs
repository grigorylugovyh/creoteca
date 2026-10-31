using System.Text.Json.Nodes;
using Creoteca.Render.Validation;

namespace Creoteca.Render.Tests;

public class SceneValidatorTests
{
    static JsonNode Fixture() => JsonNode.Parse(File.ReadAllText(Repo.Path("fixtures/scenes/logo-cta.json")))!;

    static IReadOnlyList<ValidationError> Validate(JsonNode doc) => SceneValidator.Validate(doc.ToJsonString());

    [Fact]
    public void FixtureIsValid()
    {
        Assert.Empty(Validate(Fixture()));
    }

    [Fact]
    public void MissingSchemaVersionIsSchemaError()
    {
        var doc = Fixture();
        doc.AsObject().Remove("schemaVersion");

        var error = Assert.Single(Validate(doc));
        Assert.Equal("schema", error.Code);
    }

    [Fact]
    public void UnknownBlockIsSchemaErrorWithPath()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["block"] = "carousel-3d";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("schema", error.Code);
        Assert.Equal("/scenes/0/block", error.Path);
    }

    [Fact]
    public void MissingAssetReference()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["slots"]!["logo"]!["asset"] = "nope";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("asset.missing", error.Code);
        Assert.Equal("/scenes/0/slots/logo/asset", error.Path);
    }

    [Fact]
    public void MissingBrandLogoAsset()
    {
        var doc = Fixture();
        doc["brand"]!["logo"] = "nope";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("asset.missing", error.Code);
        Assert.Equal("/brand/logo", error.Path);
    }

    [Fact]
    public void TextLongerThanSlotLimit()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["slots"]!["cta"]!["text"] = new string('а', 41);

        var error = Assert.Single(Validate(doc));
        Assert.Equal("text.tooLong", error.Code);
        Assert.Equal("/scenes/0/slots/cta/text", error.Path);
    }

    [Fact]
    public void MissingRequiredSlot()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["slots"]!.AsObject().Remove("cta");

        var error = Assert.Single(Validate(doc));
        Assert.Equal("slot.required", error.Code);
        Assert.Equal("/scenes/0/slots/cta", error.Path);
    }

    [Fact]
    public void OptionalSlotCanBeOmitted()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["slots"]!.AsObject().Remove("headline");

        Assert.Empty(Validate(doc));
    }

    [Fact]
    public void UnknownSlot()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["slots"]!["price"] = new JsonObject { ["id"] = "p", ["text"] = "490" };

        var error = Assert.Single(Validate(doc));
        Assert.Equal("slot.unknown", error.Code);
        Assert.Equal("/scenes/0/slots/price", error.Path);
    }

    [Fact]
    public void DuplicateElementId()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["slots"]!["cta"]!["id"] = "scene-1-headline";

        var error = Assert.Single(Validate(doc));
        Assert.Equal("id.duplicate", error.Code);
        Assert.Equal("/scenes/0/slots/cta/id", error.Path);
    }

    [Fact]
    public void TargetDurationOutsideSceneRange()
    {
        var doc = Fixture();
        doc["targets"]!["durations"] = new JsonArray(30);

        var error = Assert.Single(Validate(doc));
        Assert.Equal("duration.outOfRange", error.Code);
        Assert.Equal("/targets/durations/0", error.Path);
    }

    [Fact]
    public void BaseDurationOutsideOwnRange()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["duration"]!["base"] = 20;

        var error = Assert.Single(Validate(doc));
        Assert.Equal("duration.invalid", error.Code);
        Assert.Equal("/scenes/0/duration", error.Path);
    }

    [Fact]
    public void FirstSceneCannotHaveTransition()
    {
        var doc = Fixture();
        doc["scenes"]![0]!["transitionIn"] = new JsonObject { ["type"] = "crossfade" };

        var error = Assert.Single(Validate(doc));
        Assert.Equal("transition.invalid", error.Code);
        Assert.Equal("/scenes/0/transitionIn", error.Path);
    }

    [Fact]
    public void FlyToElementsMustExistInNeighbourScenes()
    {
        var doc = TimelineTests.Doc((5, 3, 12), (10, 3, 12));
        doc["scenes"]![1]!["transitionIn"] = new JsonObject { ["type"] = "flyTo", ["fromElementId"] = "s2-logo", ["toElementId"] = "s1-logo" };

        var errors = Validate(doc);

        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e is { Code: "transition.invalid", Path: "/scenes/1/transitionIn/fromElementId" });
        Assert.Contains(errors, e => e is { Code: "transition.invalid", Path: "/scenes/1/transitionIn/toElementId" });
    }

    [Fact]
    public void FlyToRequiresBothElements()
    {
        var doc = TimelineTests.Doc((5, 3, 12), (10, 3, 12));
        doc["scenes"]![1]!["transitionIn"] = new JsonObject { ["type"] = "flyTo" };

        var error = Assert.Single(Validate(doc));
        Assert.Equal("transition.invalid", error.Code);
        Assert.Equal("/scenes/1/transitionIn", error.Path);
    }

    [Fact]
    public void UnknownPlatform()
    {
        var doc = Fixture();
        doc["targets"]!["platforms"] = new JsonArray("tiktok");

        var error = Assert.Single(Validate(doc));
        Assert.Equal("platform.unknown", error.Code);
        Assert.Equal("/targets/platforms/0", error.Path);
    }

    [Fact]
    public void NoTargetAllowedByProfiles()
    {
        var doc = Fixture();
        doc["targets"]!["platforms"] = new JsonArray("yandex-direct");
        doc["targets"]!["durations"] = new JsonArray(4);

        var error = Assert.Single(Validate(doc));
        Assert.Equal("targets.none", error.Code);
        Assert.Equal("/targets", error.Path);
    }
}
