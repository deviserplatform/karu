using System.Text.RegularExpressions;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Import;

/// <summary>The model field a column maps to (add-db-import design D4).</summary>
/// <param name="Type">Int, String, Decimal, Bool, Date or DateTime.</param>
/// <param name="Required">NOT NULL, no default, not identity.</param>
/// <param name="Max">String length, or null.</param>
/// <param name="Precision">Decimal only.</param>
/// <param name="Scale">Decimal only.</param>
/// <param name="PhysicalType">The storage <c>type:</c> text (<c>character(8)</c>, <c>CHAR(8)</c>, <c>timestamp</c>), or null.</param>
public sealed record ImportFieldShape(
    FieldType Type, bool Required, int? Max, int? Precision, int? Scale, string? PhysicalType)
{
    /// <summary>The type word of the application file: <c>int</c>, <c>string</c>, <c>decimal</c>, <c>bool</c>, <c>date</c>, <c>datetime</c>.</summary>
    public string TypeName => Type switch
    {
        FieldType.Int => "int",
        FieldType.String => "string",
        FieldType.Decimal => "decimal",
        FieldType.Bool => "bool",
        FieldType.Date => "date",
        FieldType.DateTime => "datetime",
        _ => throw new InvalidOperationException($"No import type name for {Type}."),
    };
}

/// <summary>The mapping of one column: a <paramref name="Shape"/> (null when the column is ignored) and the
/// <paramref name="Warning"/> to emit for it (always set when ignored).</summary>
public sealed record ImportTypeResult(ImportFieldShape? Shape, string? Warning)
{
    public bool Ignored => Shape is null;
}

/// <summary>The per-dialect type table of the import (add-db-import design D4).</summary>
public static partial class ImportTypes
{
    public const string PostgreSql = "postgresql";
    public const string Sqlite = "sqlite";
    public const string SqlServer = "sqlserver";

    /// <summary>Largest decimal precision that is mapped.</summary>
    public const int MaxPrecision = 28;

    [GeneratedRegex(@"^\s*([A-Za-z]+)\s*\(\s*\d+\s*\)\s*$")]
    private static partial Regex SizedTypeRegex();

    [GeneratedRegex(@"\s*\(\s*\d+\s*\)")]
    private static partial Regex AnySizeRegex();

    /// <summary>True when <paramref name="native"/> is <c>name(n)</c> of one of the dialect's fixed-length character types.</summary>
    private static bool IsFixedText(string native, SchemaDialect dialect) =>
        SizedTypeRegex().Match(native) is { Success: true } m && dialect.FixedText.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>The type to declare for a date-time column without a time zone, or null when the column has one or the
    /// dialect declares none. A declared type that differs from the column's base type is used as it is (PostgreSQL
    /// <c>timestamp</c>); one that equals it keeps the column's native text with its size (SQL Server <c>datetime2(3)</c>).</summary>
    private static string? NoZoneType(string native, SchemaDialect dialect)
    {
        var baseType = SpacesRegex().Replace(AnySizeRegex().Replace(native, ""), " ").Trim().ToLowerInvariant();
        if (!dialect.NoZoneTypes.TryGetValue(baseType, out var declared)) return null;
        return string.Equals(declared, baseType, StringComparison.Ordinal) ? native : declared;
    }

    // SQLite classifies a declared type by affinity: a name that is not a numeric type (DATETIME2, TIME, POINT, UUID, JSON)
    // still gets NUMERIC or INTEGER affinity, but the column keeps the text it was given, so reading it as a number fails.
    // Only these declared names are mapped as decimal or int on SQLite; the rest of the two families is ignored.
    [GeneratedRegex(@"^(NUMERIC|DECIMAL|NUMBER|MONEY)$")]
    private static partial Regex SqliteDecimalNameRegex();

    [GeneratedRegex(@"^(INT|INTEGER|TINYINT|SMALLINT|MEDIUMINT|BIGINT|UNSIGNED BIG INT|INT2|INT4|INT8)$")]
    private static partial Regex SqliteIntegerNameRegex();

    [GeneratedRegex(@"\s*\(.*\)\s*$")]
    private static partial Regex SizeSuffixRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"^\s*(bigint|int8)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BigintRegex();

    /// <summary>The declared SQLite type name without its size, upper-cased, single-spaced (<c>DECIMAL</c> for <c>decimal (10, 2)</c>).</summary>
    private static string SqliteName(string native) =>
        SpacesRegex().Replace(SizeSuffixRegex().Replace(native.Trim(), "").ToUpperInvariant(), " ");

    /// <summary>True when <paramref name="column"/> holds integers: family Integer, and on SQLite also a declared integer
    /// type name (a <c>POINT</c> column has INTEGER affinity but holds text). Keys, references and views use it.</summary>
    public static bool IsInteger(SchemaColumn column, SchemaDialect dialect) =>
        column.Family == TypeFamily.Integer && (dialect.StrictFamilies || SqliteIntegerNameRegex().IsMatch(SqliteName(column.NativeType)));

    /// <inheritdoc cref="IsInteger(SchemaColumn, SchemaDialect)"/>
    public static bool IsInteger(SchemaColumn column, string dialect) => IsInteger(column, SchemaDialect.For(dialect));

    /// <summary>Required = NOT NULL, no default, not identity; the same rule the mapped schema check applies.</summary>
    public static bool IsRequired(SchemaColumn column) => !column.Nullable && column.Default is null && !column.IsIdentity;

    /// <summary>Maps <paramref name="column"/> for <paramref name="dialect"/> by name (<c>postgresql</c>, <c>sqlite</c> or <c>sqlserver</c>).</summary>
    /// <exception cref="ArgumentException">For another dialect.</exception>
    public static ImportTypeResult Map(SchemaColumn column, string dialect) => Map(column, SchemaDialect.For(dialect));

    /// <summary>Maps <paramref name="column"/> for <paramref name="dialect"/>. A dialect with <c>StrictFamilies</c>
    /// (PostgreSQL, SQL Server) ignores what it cannot map exactly; SQLite maps by affinity and warns.</summary>
    public static ImportTypeResult Map(SchemaColumn column, SchemaDialect dialect)
    {
        var pg = dialect.StrictFamilies;
        var required = IsRequired(column);
        var native = column.NativeType.Trim();
        ImportTypeResult Ok(FieldType type, int? max = null, int? precision = null, int? scale = null, string? physical = null,
            string? warning = null) => new(new ImportFieldShape(type, required, max, precision, scale, physical), warning);
        ImportTypeResult Ignore(string why) => new(null, why);

        var unsupported = $"column '{column.Name}' has type '{native}', which is not supported; it is ignored";
        if (!pg && column.Family == TypeFamily.Integer && !IsInteger(column, dialect)) return Ignore(unsupported);
        if (!pg && column.Family == TypeFamily.Decimal && !SqliteDecimalNameRegex().IsMatch(SqliteName(native))) return Ignore(unsupported);

        switch (column.Family)
        {
            case TypeFamily.Integer:
                // The model's int is 32 bits; a PostgreSQL or SQL Server bigint column is mapped, but a larger value fails to read.
                return pg && BigintRegex().IsMatch(native)
                    ? Ok(FieldType.Int, warning: $"column '{column.Name}' has type '{native}'; imported as int, so a value outside the 32-bit range fails to read")
                    : Ok(FieldType.Int);
            case TypeFamily.Decimal:
                if (column.Precision is >= 1 and <= MaxPrecision)
                    return Ok(FieldType.Decimal, precision: column.Precision, scale: column.Scale ?? 0);
                if (pg)
                    return Ignore($"column '{column.Name}' has type '{native}' without a precision of 1 to {MaxPrecision}; it is ignored");
                return Ok(FieldType.Decimal, precision: FieldDef.DefaultPrecision, scale: FieldDef.DefaultScale,
                    warning: $"column '{column.Name}' has type '{native}' without a precision of 1 to {MaxPrecision}; "
                        + $"imported as decimal({FieldDef.DefaultPrecision}, {FieldDef.DefaultScale})");
            case TypeFamily.Real:
                if (pg)
                    return Ignore($"column '{column.Name}' has floating-point type '{native}'; it is ignored");
                return Ok(FieldType.Decimal, precision: FieldDef.DefaultPrecision, scale: FieldDef.DefaultScale,
                    warning: $"column '{column.Name}' has type '{native}' and holds floating-point values; "
                        + $"imported as decimal({FieldDef.DefaultPrecision}, {FieldDef.DefaultScale})");
            case TypeFamily.Text:
                return Ok(FieldType.String, max: column.Length is > 0 ? column.Length : null,
                    physical: IsFixedText(native, dialect) ? native : null);
            case TypeFamily.Boolean:
                return Ok(FieldType.Bool);
            case TypeFamily.Date:
                return Ok(FieldType.Date);
            case TypeFamily.DateTime:
                return Ok(FieldType.DateTime, physical: NoZoneType(native, dialect));
            default:
                return Ignore(native.Length == 0 ? $"column '{column.Name}' has no declared type; it is ignored" : unsupported);
        }
    }

    /// <summary>Largest length given to a string key whose column declares none (add-record-keys design D15).</summary>
    public const int DefaultStringKeyMax = 255;

    /// <summary>True when <paramref name="column"/> can hold a key of <paramref name="keyType"/> (<c>int</c>, <c>uuid</c> or
    /// <c>string</c>): an integer column, a uuid column or a text column.</summary>
    internal static bool HoldsKey(SchemaColumn column, string keyType, SchemaDialect dialect) => keyType switch
    {
        ImportKeyTypes.Uuid => column.Family == TypeFamily.Uuid,
        ImportKeyTypes.String => column.Family == TypeFamily.Text,
        _ => IsInteger(column, dialect),
    };

    /// <summary>The physical <c>type:</c> of an id or reference column: the native integer type (<c>smallint</c>,
    /// <c>integer</c>, <c>bigint</c>, <c>tinyint</c>) when the dialect declares key types (PostgreSQL, SQL Server) and null on
    /// SQLite (D5); null for a uuid column; the declared text of a fixed-length character column (<c>char(2)</c>) on every
    /// dialect, null for other text columns.</summary>
    public static string? KeyPhysicalType(SchemaColumn column, SchemaDialect dialect) => column.Family switch
    {
        TypeFamily.Uuid => null,
        TypeFamily.Text => IsFixedText(column.NativeType.Trim(), dialect) ? column.NativeType.Trim() : null,
        _ => dialect.DeclaresKeyTypes ? column.NativeType.Trim() : null,
    };

    /// <inheritdoc cref="KeyPhysicalType(SchemaColumn, SchemaDialect)"/>
    public static string? KeyPhysicalType(SchemaColumn column, string dialect) => KeyPhysicalType(column, SchemaDialect.For(dialect));
}
