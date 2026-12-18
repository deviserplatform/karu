using Karu.Metamodel;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>The column type of a timestamp stored and compared to the millisecond.</summary>
    public const string StampColumn = "datetimeoffset(3)";

    /// <summary>A SQL literal (quotes included) of the UTC time <paramref name="utc"/> written <c>yyyy-MM-dd HH:mm:ss.fff</c>,
    /// for a <see cref="StampColumn"/>.</summary>
    public static string StampLiteral(string utc) => $"'{utc} +00:00'";

    /// <summary>The form in which a decimal query parameter reaches the database: the decimal here.</summary>
    public static object SqlDecimalParameter(decimal value) => value;

    /// <summary>The form in which a date query parameter reaches the database: the date here.</summary>
    public static object SqlDateParameter(DateOnly value) => value;

    /// <summary>The name of a dialect that is not this provider's.</summary>
    public const string SqlOtherDialect = "sqlite";

    /// <summary>SQL Server keeps the case of an alias, so the select list writes it as it is, in the quoting of T-SQL.</summary>
    public static string SqlMixedCaseAlias(string alias) => $"[{alias}]";

    /// <summary>A statement that is valid to prepare but fails when a row is read (division by zero).</summary>
    public const string SqlFailsWhenExecuted = "SELECT 1 / (id - id) AS n FROM catalogue_product";

    /// <summary>The data source of a model of sql queries for this provider: SQL Server needs a read-only login (KARU202).</summary>
    public static DataSourceDef SqlDataSource() =>
        new("sql", "sqlserver", null, "KARU_SQLSERVER", ReadOnlyConnectionEnv: "KARU_SQLSERVER_READONLY");

    /// <summary>Statements creating and filling <c>catalogue_brand</c> (Lumina, Nova, Orbit) and <c>sale</c> (4 rows).</summary>
    public static readonly string[] SqlServiceSeed =
    [
        "CREATE TABLE catalogue_brand (id bigint IDENTITY(1,1) PRIMARY KEY, name nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL)",
        "INSERT INTO catalogue_brand (name) VALUES (N'Lumina'), (N'Nova'), (N'Orbit')",
        "CREATE TABLE sale (id bigint PRIMARY KEY, placed date NOT NULL, amount decimal(12,2) NOT NULL, stamp datetimeoffset(3) NOT NULL, flag bit NOT NULL, qty bigint NOT NULL)",
        "INSERT INTO sale (id, placed, amount, stamp, flag, qty) VALUES " +
            "(1, '2026-02-28', 10.50, '2026-02-28 23:59:59.999 +00:00', 0, 1), " +
            "(2, '2026-03-01', 10.50, '2026-03-01 00:00:00.000 +00:00', 1, 2), " +
            "(3, '2026-03-01', 10.49, '2026-03-01 08:30:00.000 +00:00', 1, 3), " +
            "(4, '2026-03-02', 99.00, '2026-03-02 12:00:00.000 +00:00', 0, 4)",
    ];

    /// <summary>Statements creating and filling <c>catalogue_product</c> (a, 1; b, 2).</summary>
    public static readonly string[] SqlProductSeed =
    [
        "CREATE TABLE catalogue_product (id bigint IDENTITY(1,1) PRIMARY KEY, name nvarchar(200) COLLATE Latin1_General_100_BIN2, price decimal(12,2))",
        "INSERT INTO catalogue_product (name, price) VALUES (N'a', 1), (N'b', 2)",
    ];

    /// <summary>Statements creating and filling <c>t</c> (<c>v</c> = a, b).</summary>
    public static readonly string[] SqlSessionSeed =
    [
        "CREATE TABLE t (id bigint IDENTITY(1,1) PRIMARY KEY, v nvarchar(200) COLLATE Latin1_General_100_BIN2)",
        "INSERT INTO t (v) VALUES (N'a'), (N'b')",
    ];
}
