namespace Creoteca.Render.Model;

public enum SlotKind { Text, Asset }

public sealed record SlotDefinition(string Name, SlotKind Kind, bool Required, int MaxLength = 0);

public sealed record BlockDefinition(string Name, IReadOnlyList<SlotDefinition> Slots);

public static class BlockCatalog
{
    public static readonly IReadOnlyDictionary<string, BlockDefinition> Blocks = new Dictionary<string, BlockDefinition>
    {
        ["logo-cta"] = new("logo-cta",
        [
            new("logo", SlotKind.Asset, Required: true),
            new("headline", SlotKind.Text, Required: false, MaxLength: 40),
            new("cta", SlotKind.Text, Required: true, MaxLength: 20),
        ]),
    };
}
