namespace Creoteca.Render.Model;

public enum SlotKind { Text, Asset, List, AssetList }

public sealed record SlotDefinition(string Name, SlotKind Kind, bool Required, int MaxLength = 0, int MinItems = 0, int MaxItems = 0, string[]? AssetKinds = null);

public sealed record BlockDefinition(string Name, IReadOnlyList<SlotDefinition> Slots, bool HasLayers = false);

public static class BlockCatalog
{
    public const int LayerTextMaxLength = 80;

    public static readonly IReadOnlyDictionary<string, BlockDefinition> Blocks = new Dictionary<string, BlockDefinition>
    {
        ["big-text"] = new("big-text",
        [
            new("headline", SlotKind.Text, Required: true, MaxLength: 60),
            new("subline", SlotKind.Text, Required: false, MaxLength: 80),
        ]),
        ["number-highlight"] = new("number-highlight",
        [
            new("value", SlotKind.Text, Required: true, MaxLength: 12),
            new("label", SlotKind.Text, Required: true, MaxLength: 50),
            new("caption", SlotKind.Text, Required: false, MaxLength: 80),
        ]),
        ["quote"] = new("quote",
        [
            new("text", SlotKind.Text, Required: true, MaxLength: 160),
            new("author", SlotKind.Text, Required: false, MaxLength: 40),
        ]),
        ["icon-list"] = new("icon-list",
        [
            new("title", SlotKind.Text, Required: false, MaxLength: 50),
            new("items", SlotKind.List, Required: true, MaxLength: 40, MinItems: 2, MaxItems: 5),
        ]),
        ["split-compare"] = new("split-compare",
        [
            new("leftTitle", SlotKind.Text, Required: true, MaxLength: 20),
            new("leftText", SlotKind.Text, Required: false, MaxLength: 60),
            new("rightTitle", SlotKind.Text, Required: true, MaxLength: 20),
            new("rightText", SlotKind.Text, Required: false, MaxLength: 60),
        ]),
        ["image-caption"] = new("image-caption",
        [
            new("image", SlotKind.Asset, Required: true, AssetKinds: ["image"]),
            new("caption", SlotKind.Text, Required: false, MaxLength: 70),
        ]),
        ["illustration"] = new("illustration",
        [
            new("illustration", SlotKind.Asset, Required: true, AssetKinds: ["svg", "image"]),
            new("caption", SlotKind.Text, Required: false, MaxLength: 60),
        ]),
        ["logo-cta"] = new("logo-cta",
        [
            new("logo", SlotKind.Asset, Required: true, AssetKinds: ["svg", "image"]),
            new("headline", SlotKind.Text, Required: false, MaxLength: 40),
            new("cta", SlotKind.Text, Required: true, MaxLength: 20),
        ]),
        ["gallery"] = new("gallery",
        [
            new("images", SlotKind.AssetList, Required: true, MinItems: 2, MaxItems: 6, AssetKinds: ["image"]),
            new("caption", SlotKind.Text, Required: false, MaxLength: 50),
        ]),
        ["video-clip"] = new("video-clip",
        [
            new("video", SlotKind.Asset, Required: true, AssetKinds: ["video"]),
            new("caption", SlotKind.Text, Required: false, MaxLength: 70),
        ]),
        ["freeform"] = new("freeform", [], HasLayers: true),
    };
}
