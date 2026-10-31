using System.Text.Json;
using Creoteca.Render.Model;

namespace Creoteca.Render.Platforms;

public sealed class PlatformProfiles(IReadOnlyDictionary<string, PlatformProfile> profiles)
{
    static readonly Lazy<PlatformProfiles> DefaultProfiles = new(() => Load(Path.Combine(AppContext.BaseDirectory, "platforms")));

    public static PlatformProfiles Default => DefaultProfiles.Value;

    public static PlatformProfiles Load(string directory) =>
        new(Directory.GetFiles(directory, "*.json")
            .Select(f => JsonSerializer.Deserialize<PlatformProfile>(File.ReadAllText(f), SceneDocument.JsonOptions)!)
            .ToDictionary(p => p.Id));

    public bool TryGet(string id, out PlatformProfile profile) => profiles.TryGetValue(id, out profile!);

    public PlatformProfile Get(string id) =>
        profiles.TryGetValue(id, out var profile) ? profile : throw new KeyNotFoundException($"Unknown platform '{id}'");
}
