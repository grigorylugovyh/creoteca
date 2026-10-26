using Creoteca.Render.Validation;

namespace Creoteca.Render;

public sealed class InvalidDocumentException(IReadOnlyList<ValidationError> errors)
    : Exception(string.Join(Environment.NewLine, errors.Select(e => $"{e.Path}: {e.Code} {e.Message}")))
{
    public IReadOnlyList<ValidationError> Errors { get; } = errors;
}
