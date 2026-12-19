namespace Karu.Data.Schema;

/// <summary>
/// What the mapped schema check and the importer need to know about a dialect (add-sqlserver-existing-databases design D4).
/// Data only: loops and branching stay in the check and the importer.
/// </summary>
/// <param name="Name"><c>sqlite</c>, <c>postgresql</c> or <c>sqlserver</c>.</param>
/// <param name="Names">How catalog names compare.</param>
/// <param name="HasSchemas">The database has schemas to qualify tables with.</param>
/// <param name="StrictFamilies">Decimal, boolean, date and datetime columns must match the field type exactly.</param>
/// <param name="UuidColumn">The column type a uuid key needs.</param>
/// <param name="NoZoneTypes">Date-time types without a time zone that the mapping must declare: the native type (lower case, as the
/// reader reports it) to the type text to declare. Empty when none.</param>
/// <param name="DeclaresKeyTypes">Import writes the native type of keys and references.</param>
/// <param name="FixedText">Lower-case names of the fixed-length character types whose <c>name(n)</c> form import keeps as <c>type:</c>.</param>
/// <param name="Aliases">Declared type names, lower case with spaces removed, to the canonical name used to compare them; empty when none.</param>
/// <param name="Sequences">The database has sequences the reader reports.</param>
public sealed record SchemaDialect(
    string Name,
    StringComparer Names,
    bool HasSchemas,
    bool StrictFamilies,
    string UuidColumn,
    IReadOnlyDictionary<string, string> NoZoneTypes,
    bool DeclaresKeyTypes,
    IReadOnlyList<string> FixedText,
    IReadOnlyDictionary<string, string> Aliases,
    bool Sequences)
{
    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    public static SchemaDialect Sqlite { get; } = new("sqlite", StringComparer.OrdinalIgnoreCase, false, false, "text",
        None, false, ["char", "character"], None, false);

    public static SchemaDialect PostgreSql { get; } = new("postgresql", StringComparer.Ordinal, true, true, "uuid",
        new Dictionary<string, string> { ["timestamp without time zone"] = "timestamp" }, true, ["char", "character"],
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["int"] = "integer", ["int4"] = "integer", ["int8"] = "bigint", ["int2"] = "smallint",
            ["varchar"] = "charactervarying", ["char"] = "character", ["bpchar"] = "character",
            ["timestamp"] = "timestampwithouttimezone", ["timestamptz"] = "timestampwithtimezone",
            ["time"] = "timewithouttimezone", ["timetz"] = "timewithtimezone",
            ["bool"] = "boolean", ["decimal"] = "numeric", ["float8"] = "doubleprecision", ["float4"] = "real",
        }, true);

    public static SchemaDialect SqlServer { get; } = new("sqlserver", StringComparer.OrdinalIgnoreCase, true, true, "uniqueidentifier",
        new Dictionary<string, string> { ["datetime"] = "datetime", ["datetime2"] = "datetime2", ["smalldatetime"] = "smalldatetime" },
        true, ["char", "nchar"],
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["integer"] = "int", ["numeric"] = "decimal", ["timestamp"] = "rowversion", ["doubleprecision"] = "float",
        }, true);

    /// <summary>The row of <paramref name="dialect"/> (case-insensitive).</summary>
    /// <exception cref="ArgumentException">The name is none of <c>sqlite</c>, <c>postgresql</c>, <c>sqlserver</c>.</exception>
    public static SchemaDialect For(string dialect) =>
        dialect?.ToLowerInvariant() switch
        {
            "sqlite" => Sqlite,
            "postgresql" => PostgreSql,
            "sqlserver" => SqlServer,
            _ => throw new ArgumentException($"Unknown dialect '{dialect}'.", nameof(dialect)),
        };
}
