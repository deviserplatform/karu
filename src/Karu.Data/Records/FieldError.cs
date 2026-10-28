namespace Karu.Data.Records;

/// <summary>A rule violation; <see cref="Field"/> is null when the error belongs to no single field.</summary>
public sealed record FieldError(string? Field, string Code, string Message);
