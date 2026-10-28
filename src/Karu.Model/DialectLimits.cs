namespace Karu.Model;

/// <summary>What the active database dialect can store. Passed in by the caller (CLI, runtime) so Karu.Model
/// never references a dialect provider.</summary>
/// <param name="Dialect">Dialect name as written in infra/datasources.yaml.</param>
/// <param name="MaxDecimalPrecision">Largest decimal precision the dialect stores exactly.</param>
public sealed record DialectLimits(string Dialect, int MaxDecimalPrecision)
{
    /// <summary>SQLite stores decimals as REAL, exact to 15 significant digits.</summary>
    public static DialectLimits Sqlite { get; } = new("sqlite", 15);
}
