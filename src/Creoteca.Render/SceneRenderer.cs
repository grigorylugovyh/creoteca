using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;

namespace Creoteca.Render;

public static class SceneRenderer
{
    public static async Task RenderAsync(string documentJson, string assetRoot, RenderTarget target, string outputPath, string? musicDirectory = null)
    {
        var errors = SceneValidator.Validate(documentJson);
        if (errors.Count > 0)
            throw new InvalidDocumentException(errors);

        var music = SceneDocument.Parse(documentJson).Music;
        var musicPath = music is null ? null : FindTrack(musicDirectory, music);
        if (music is not null && musicPath is null)
            throw new InvalidDocumentException([new("/music", "music.missing", $"Track '{music}' is not in the music library")]);

        await using var session = await PlayerSession.OpenAsync(documentJson, assetRoot, target);
        var layoutErrors = await LayoutValidator.ValidateAsync(session, documentJson);
        if (layoutErrors.Count > 0)
            throw new InvalidDocumentException(layoutErrors);

        await using var encoder = Mp4Encoder.Start(outputPath, target, musicPath);
        await session.RenderFramesAsync(0, target.FrameCount, encoder.WriteFrameAsync);
        await encoder.CompleteAsync();
    }

    public static async Task RenderCompositionAsync(string compositionJson, string assetRoot, RenderTarget target, string outputPath)
    {
        var composition = Composition.Parse(compositionJson);
        await using var session = await PlayerSession.OpenCompositionAsync(composition, assetRoot, target);
        var errors = (await CompositionLinter.LintAsync(session, composition)).Where(e => HardRules.Breakage.Contains(e.Code)).ToList();
        if (errors.Count > 0)
            throw new InvalidDocumentException(errors);

        await using var encoder = Mp4Encoder.Start(outputPath, target, null);
        await session.RenderFramesAsync(0, target.FrameCount, encoder.WriteFrameAsync);
        await encoder.CompleteAsync();
    }

    static string? FindTrack(string? directory, string id) =>
        directory is not null && Directory.Exists(directory)
            ? Directory.GetFiles(directory, $"{id}.*").FirstOrDefault(f => TrackExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            : null;

    static readonly string[] TrackExtensions = [".mp3", ".m4a", ".aac", ".wav", ".ogg", ".flac"];
}
