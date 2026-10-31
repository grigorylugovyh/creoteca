using System.Text.RegularExpressions;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using NJsonSchema;

namespace Creoteca.Render.Validation;

public static partial class SceneValidator
{
    static readonly Lazy<JsonSchema> Schema = new(() =>
    {
        using var stream = typeof(SceneValidator).Assembly.GetManifestResourceStream("Creoteca.Render.Schema.scene-document.v1.schema.json")!;
        using var reader = new StreamReader(stream);
        return JsonSchema.FromJsonAsync(reader.ReadToEnd()).GetAwaiter().GetResult();
    });

    public static IReadOnlyList<ValidationError> Validate(string json)
    {
        var schemaErrors = Schema.Value.Validate(json);
        if (schemaErrors.Count > 0)
            return schemaErrors.SelectMany(Flatten).Select(e => new ValidationError(ToPointer(e.Path, e.Property), "schema", e.ToString())).ToList();

        var errors = new List<ValidationError>();
        var doc = SceneDocument.Parse(json);
        CheckIds(doc, errors);
        CheckAssets(doc, errors);
        CheckSlots(doc, errors);
        CheckDurations(doc, errors);
        CheckTransitions(doc, errors);
        CheckTargets(doc, PlatformProfiles.Default, errors);
        return errors;
    }

    static void CheckTransitions(SceneDocument doc, List<ValidationError> errors)
    {
        for (var i = 0; i < doc.Scenes.Count; i++)
        {
            var transition = doc.Scenes[i].TransitionIn;
            var path = $"/scenes/{i}/transitionIn";
            if (i == 0 && transition.Type != "cut")
            {
                errors.Add(new(path, "transition.invalid", "The first scene can only start with a cut"));
                continue;
            }
            if (transition.Type != "flyTo")
                continue;
            if (transition.FromElementId is null || transition.ToElementId is null)
            {
                errors.Add(new(path, "transition.invalid", "flyTo needs fromElementId and toElementId"));
                continue;
            }
            if (!doc.Scenes[i - 1].ElementIds().Contains(transition.FromElementId))
                errors.Add(new($"{path}/fromElementId", "transition.invalid", $"Element '{transition.FromElementId}' is not in the previous scene"));
            if (!doc.Scenes[i].ElementIds().Contains(transition.ToElementId))
                errors.Add(new($"{path}/toElementId", "transition.invalid", $"Element '{transition.ToElementId}' is not in this scene"));
        }
    }

    static void CheckTargets(SceneDocument doc, PlatformProfiles profiles, List<ValidationError> errors)
    {
        var unknown = false;
        for (var i = 0; i < doc.Targets.Platforms.Count; i++)
        {
            if (profiles.TryGet(doc.Targets.Platforms[i], out _))
                continue;
            errors.Add(new($"/targets/platforms/{i}", "platform.unknown", $"Platform '{doc.Targets.Platforms[i]}' has no profile"));
            unknown = true;
        }
        if (unknown)
            return;

        var plan = RenderTargets.Resolve(doc.Targets, profiles);
        if (plan.Targets.Count == 0)
            errors.Add(new("/targets", "targets.none", "No render target is allowed: " + string.Join("; ", plan.Skipped.Select(s => $"{s.Platform}-{s.Format}-{s.Duration}s {s.Reason}"))));
    }

    static void CheckIds(SceneDocument doc, List<ValidationError> errors)
    {
        var assetIds = new HashSet<string>();
        for (var i = 0; i < doc.Assets.Count; i++)
            if (!assetIds.Add(doc.Assets[i].Id))
                errors.Add(new($"/assets/{i}/id", "id.duplicate", $"Asset id '{doc.Assets[i].Id}' is used more than once"));

        var nodeIds = new HashSet<string>();
        for (var i = 0; i < doc.Scenes.Count; i++)
        {
            var scene = doc.Scenes[i];
            if (!nodeIds.Add(scene.Id))
                errors.Add(new($"/scenes/{i}/id", "id.duplicate", $"Id '{scene.Id}' is used more than once"));
            foreach (var (name, element) in scene.Slots)
            {
                AddId(nodeIds, element.Id, $"/scenes/{i}/slots/{name}/id", errors);
                for (var k = 0; k < (element.Items?.Count ?? 0); k++)
                    AddId(nodeIds, element.Items![k].Id, $"/scenes/{i}/slots/{name}/items/{k}/id", errors);
            }
            for (var j = 0; j < (scene.Layers?.Count ?? 0); j++)
                AddId(nodeIds, scene.Layers![j].Id, $"/scenes/{i}/layers/{j}/id", errors);
        }
    }

    static void AddId(HashSet<string> ids, string id, string path, List<ValidationError> errors)
    {
        if (!ids.Add(id))
            errors.Add(new(path, "id.duplicate", $"Id '{id}' is used more than once"));
    }

    static void CheckAssets(SceneDocument doc, List<ValidationError> errors)
    {
        var assetIds = doc.Assets.Select(a => a.Id).ToHashSet();
        if (doc.Brand.Logo is { } logo && !assetIds.Contains(logo))
            errors.Add(new("/brand/logo", "asset.missing", $"Asset '{logo}' does not exist"));

        for (var a = 0; a < doc.Assets.Count; a++)
        {
            var asset = doc.Assets[a];
            if (asset.Kind == "video" && asset.Video is null)
                errors.Add(new($"/assets/{a}", "asset.video", $"Video asset '{asset.Id}' needs duration and fragment"));
            else if (asset.Video is { } v && (v.Start >= v.End || v.End > v.Duration))
                errors.Add(new($"/assets/{a}/video", "asset.video", $"Fragment {v.Start}..{v.End} s must lie inside 0..{v.Duration} s"));
        }

        for (var i = 0; i < doc.Scenes.Count; i++)
        {
            foreach (var (name, element) in doc.Scenes[i].Slots)
            {
                if (element.Asset is { } asset && !assetIds.Contains(asset))
                    errors.Add(new($"/scenes/{i}/slots/{name}/asset", "asset.missing", $"Asset '{asset}' does not exist"));
                for (var k = 0; k < (element.Items?.Count ?? 0); k++)
                    if (element.Items![k].Asset is { } itemAsset && !assetIds.Contains(itemAsset))
                        errors.Add(new($"/scenes/{i}/slots/{name}/items/{k}/asset", "asset.missing", $"Asset '{itemAsset}' does not exist"));
            }
            for (var j = 0; j < (doc.Scenes[i].Layers?.Count ?? 0); j++)
                if (doc.Scenes[i].Layers![j].Asset is { } asset && !assetIds.Contains(asset))
                    errors.Add(new($"/scenes/{i}/layers/{j}/asset", "asset.missing", $"Asset '{asset}' does not exist"));
        }
    }

    static void CheckAssetKind(string assetId, SlotDefinition slot, string path, Dictionary<string, Asset> assets, List<ValidationError> errors)
    {
        if (slot.AssetKinds is { } kinds && assets.TryGetValue(assetId, out var asset) && !kinds.Contains(asset.Kind))
            errors.Add(new(path, "asset.kind", $"Slot '{slot.Name}' accepts {string.Join(", ", kinds)}, asset '{assetId}' is {asset.Kind}"));
    }

    static void CheckAssetItems(List<SlotElement> items, SlotDefinition slot, string path, Dictionary<string, Asset> assets, List<ValidationError> errors)
    {
        if (items.Count < slot.MinItems || items.Count > slot.MaxItems)
            errors.Add(new(path, "slot.items", $"Slot '{slot.Name}' needs {slot.MinItems}..{slot.MaxItems} items, got {items.Count}"));
        for (var k = 0; k < items.Count; k++)
        {
            if (items[k].Asset is { } asset)
                CheckAssetKind(asset, slot, $"{path}/items/{k}/asset", assets, errors);
            else
                errors.Add(new($"{path}/items/{k}", "slot.kind", "Item requires an asset"));
        }
    }

    static void CheckSlots(SceneDocument doc, List<ValidationError> errors)
    {
        var assets = doc.Assets.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        for (var i = 0; i < doc.Scenes.Count; i++)
        {
            var scene = doc.Scenes[i];
            if (!BlockCatalog.Blocks.TryGetValue(scene.Block, out var block))
            {
                errors.Add(new($"/scenes/{i}/block", "block.unsupported", $"Block '{scene.Block}' is not implemented"));
                continue;
            }

            foreach (var slot in block.Slots)
                if (slot.Required && !scene.Slots.ContainsKey(slot.Name))
                    errors.Add(new($"/scenes/{i}/slots/{slot.Name}", "slot.required", $"Slot '{slot.Name}' is required by block '{block.Name}'"));

            foreach (var (name, element) in scene.Slots)
            {
                var path = $"/scenes/{i}/slots/{name}";
                var slot = block.Slots.FirstOrDefault(s => s.Name == name);
                if (slot is null)
                    errors.Add(new(path, "slot.unknown", $"Block '{block.Name}' has no slot '{name}'"));
                else if (slot.Kind == SlotKind.Text && element.Text is null)
                    errors.Add(new(path, "slot.kind", $"Slot '{name}' requires text"));
                else if (slot.Kind == SlotKind.Asset && element.Asset is null)
                    errors.Add(new(path, "slot.kind", $"Slot '{name}' requires an asset"));
                else if (slot.Kind is SlotKind.List or SlotKind.AssetList && element.Items is null)
                    errors.Add(new(path, "slot.kind", $"Slot '{name}' requires items"));
                else if (slot.Kind == SlotKind.Text)
                    CheckText(element.Text!, slot.MaxLength, $"{path}/text", errors);
                else if (slot.Kind == SlotKind.List)
                    CheckItems(element.Items!, slot, path, errors);
                else if (slot.Kind == SlotKind.Asset)
                    CheckAssetKind(element.Asset!, slot, $"{path}/asset", assets, errors);
                else
                    CheckAssetItems(element.Items!, slot, path, assets, errors);
            }

            CheckLayers(scene, block, i, errors);
        }
    }

    static void CheckText(string text, int maxLength, string path, List<ValidationError> errors)
    {
        if (text.Length > maxLength)
            errors.Add(new(path, "text.tooLong", $"Text is {text.Length} characters, limit is {maxLength}"));
    }

    static void CheckItems(List<SlotElement> items, SlotDefinition slot, string path, List<ValidationError> errors)
    {
        if (items.Count < slot.MinItems || items.Count > slot.MaxItems)
            errors.Add(new(path, "slot.items", $"Slot '{slot.Name}' needs {slot.MinItems}..{slot.MaxItems} items, got {items.Count}"));
        for (var k = 0; k < items.Count; k++)
        {
            var itemPath = $"{path}/items/{k}";
            if (items[k].Text is not { } text)
                errors.Add(new(itemPath, "slot.kind", "List item requires text"));
            else
                CheckText(text, slot.MaxLength, $"{itemPath}/text", errors);
            if (items[k].Icon is { } icon && !IconLibrary.Default.Contains(icon))
                errors.Add(new($"{itemPath}/icon", "icon.unknown", $"Icon '{icon}' is not in the library"));
        }
    }

    static void CheckLayers(Scene scene, BlockDefinition block, int i, List<ValidationError> errors)
    {
        if (!block.HasLayers)
        {
            if (scene.Layers is not null)
                errors.Add(new($"/scenes/{i}/layers", "layers.unexpected", $"Block '{block.Name}' does not use layers"));
            return;
        }
        if (scene.Layers is not { Count: > 0 } layers)
        {
            errors.Add(new($"/scenes/{i}", "layers.required", $"Block '{block.Name}' needs at least one layer"));
            return;
        }
        for (var j = 0; j < layers.Count; j++)
        {
            var layer = layers[j];
            var path = $"/scenes/{i}/layers/{j}";
            if (layer.X + layer.Width > 1 || layer.Y + layer.Height > 1)
                errors.Add(new(path, "layer.bounds", "Layer must fit inside the frame"));
            if (layer.Kind == "text" && layer.Text is null || layer.Kind == "image" && layer.Asset is null)
                errors.Add(new(path, "layer.kind", $"Layer of kind '{layer.Kind}' misses its content"));
            if (layer.Text is { } text)
                CheckText(text, BlockCatalog.LayerTextMaxLength, $"{path}/text", errors);
        }
    }

    static void CheckDurations(SceneDocument doc, List<ValidationError> errors)
    {
        for (var i = 0; i < doc.Scenes.Count; i++)
        {
            var d = doc.Scenes[i].Duration;
            if (d.Min > d.Base || d.Base > d.Max)
                errors.Add(new($"/scenes/{i}/duration", "duration.invalid", $"Expected min <= base <= max, got {d.Min} <= {d.Base} <= {d.Max}"));
        }

        var min = doc.Scenes.Sum(s => s.Duration.Min);
        var max = doc.Scenes.Sum(s => s.Duration.Max);
        for (var i = 0; i < doc.Targets.Durations.Count; i++)
        {
            var target = doc.Targets.Durations[i];
            if (target < min || target > max)
                errors.Add(new($"/targets/durations/{i}", "duration.outOfRange", $"Scenes can stretch to {min}..{max} s, target is {target} s"));
        }
    }

    static IEnumerable<NJsonSchema.Validation.ValidationError> Flatten(NJsonSchema.Validation.ValidationError error) =>
        error is NJsonSchema.Validation.ChildSchemaValidationError child && child.Errors.Count > 0
            ? child.Errors.Values.SelectMany(e => e).SelectMany(Flatten)
            : [error];

    static string ToPointer(string? schemaPath, string? property)
    {
        var path = (schemaPath ?? "#").TrimStart('#');
        path = IndexPattern().Replace(path, "/$1").Replace('.', '/');
        if (property is not null && !path.EndsWith("/" + property))
            path += "/" + property;
        return path;
    }

    [GeneratedRegex(@"\[(\d+)\]")]
    private static partial Regex IndexPattern();
}
