namespace Creoteca.Render.Validation;

public sealed record ValidationError(string Path, string Code, string Message);
