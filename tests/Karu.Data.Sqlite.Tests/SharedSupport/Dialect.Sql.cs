using Karu.Metamodel;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>A SQL literal (quotes included) for a <c>deleted_at</c> value, the same instant on every provider.</summary>
    public const string DeletedAtLiteral = "'2026-10-29 10:00:00.000'";

    /// <summary>SQL returning 1 when the table <paramref name="table"/> exists in the current database, else 0.</summary>
    public static string TableExistsSql(string table) => $"SELECT COUNT(*) FROM sqlite_master WHERE name='{table}'";

    /// <summary>The column type of a timestamp stored and compared to the millisecond.</summary>
    public const string StampColumn = "TEXT";

    /// <summary>A SQL literal (quotes included) of the UTC time <paramref name="utc"/> written <c>yyyy-MM-dd HH:mm:ss.fff</c>,
    /// for a <see cref="StampColumn"/>.</summary>
    public static string StampLiteral(string utc) => $"'{utc}'";

    /// <summary>The form in which a decimal query parameter reaches the database: a double here.</summary>
    public static object SqlDecimalParameter(decimal value) => (double)value;

    /// <summary>The form in which a date query parameter reaches the database: its text here.</summary>
    public static object SqlDateParameter(DateOnly value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The name of a dialect that is not this provider's.</summary>
    public const string SqlOtherDialect = "postgresql";

    /// <summary>An alias with upper-case letters as the select list must write it for the database to keep its case.</summary>
    public static string SqlMixedCaseAlias(string alias) => alias;

    /// <summary>A statement that is valid to prepare but fails when a row is read.</summary>
    public const string SqlFailsWhenExecuted = "SELECT abs(-9223372036854775808) AS n FROM catalogue_product";

    /// <summary>The data source of a model of sql queries for this provider.</summary>
    public static DataSourceDef SqlDataSource() => new("default", "sqlite", null);

    /// <summary>Statements creating and filling <c>catalogue_brand</c> (Lumina, Nova, Orbit) and <c>sale</c> (4 rows).</summary>
    public static readonly string[] SqlServiceSeed =
    [
        "CREATE TABLE catalogue_brand (id INTEGER PRIMARY KEY, name TEXT NOT NULL)",
        "INSERT INTO catalogue_brand (name) VALUES ('Lumina'), ('Nova'), ('Orbit')",
        "CREATE TABLE sale (id INTEGER PRIMARY KEY, placed TEXT NOT NULL, amount REAL NOT NULL, stamp TEXT NOT NULL, flag INTEGER NOT NULL)",
        "INSERT INTO sale (id, placed, amount, stamp, flag) VALUES " +
            "(1, '2026-02-28', 10.50, '2026-02-28 23:59:59.999', 0), " +
            "(2, '2026-03-01', 10.50, '2026-03-01 00:00:00.000', 1), " +
            "(3, '2026-03-01', 10.49, '2026-03-01 08:30:00.000', 1), " +
            "(4, '2026-03-02', 99.00, '2026-03-02 12:00:00.000', 0)",
    ];

    /// <summary>Statements creating and filling <c>catalogue_product</c> (a, 1; b, 2).</summary>
    public static readonly string[] SqlProductSeed =
    [
        "CREATE TABLE catalogue_product (id INTEGER PRIMARY KEY, name TEXT, price REAL)",
        "INSERT INTO catalogue_product (name, price) VALUES ('a', 1), ('b', 2)",
    ];

    /// <summary>Statements creating and filling <c>t</c> (<c>v</c> = a, b).</summary>
    public static readonly string[] SqlSessionSeed =
    [
        "CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)",
        "INSERT INTO t (v) VALUES ('a'), ('b')",
    ];
}
