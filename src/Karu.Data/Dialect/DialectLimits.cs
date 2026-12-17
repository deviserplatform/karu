namespace Karu.Data.Dialect;

/// <summary>Limits a dialect imposes on statements.</summary>
/// <param name="MaxParameters">Maximum number of bound parameters in one statement.</param>
/// <param name="MaxDecimalPrecision">Largest decimal precision the dialect stores exactly.</param>
/// <param name="MaxIndexKeyBytes">Largest index key in bytes; null when the dialect has no practical limit.</param>
/// <param name="MaxPrimaryKeyBytes">Largest primary key in bytes; null when the dialect has no practical limit.</param>
public sealed record DialectLimits(int MaxParameters, int MaxDecimalPrecision, int? MaxIndexKeyBytes = null, int? MaxPrimaryKeyBytes = null);
