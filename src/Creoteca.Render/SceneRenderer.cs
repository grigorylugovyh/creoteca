using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;
using Creoteca.Render.Validation;

namespace Creoteca.Render;

public static class SceneRenderer
{
    public static async Task RenderAsync(string documentJson, string assetRoot, RenderTarget target, string outputPath)
    {
        var errors = SceneValidator.Validate(documentJson);
        if (errors.Count > 0)
            throw new InvalidDocumentException(errors);

        await using var session = await PlayerSession.OpenAsync(documentJson, assetRoot, target);
        var layoutErrors = await LayoutValidator.ValidateAsync(session, documentJson);
        if (layoutErrors.Count > 0)
            throw new InvalidDocumentException(layoutErrors);

        await using var encoder = Mp4Encoder.Start(outputPath, target);
        await session.RenderFramesAsync(0, target.FrameCount, encoder.WriteFrameAsync);
        await encoder.CompleteAsync();
    }
}
