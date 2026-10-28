namespace Karu.Data.Dialect;

/// <summary>Limits a dialect imposes on statements.</summary>
/// <param name="MaxParameters">Maximum number of bound parameters in one statement.</param>
/// <param name="MaxDecimalPrecision">Largest decimal precision the dialect stores exactly.</param>
public sealed record DialectLimits(int MaxParameters, int MaxDecimalPrecision);
