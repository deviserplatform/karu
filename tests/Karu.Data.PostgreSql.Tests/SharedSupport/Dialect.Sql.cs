using Karu.Metamodel;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>A SQL literal (quotes included) for a <c>deleted_at</c> value, the same instant on every provider.</summary>
    public const string DeletedAtLiteral = "'2026-10-29T10:00:00Z'";

    /// <summary>SQL returning 1 when the table <paramref name="table"/> exists in the current database, else 0.</summary>
    public static string TableExistsSql(string table) =>
        $"SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = '{table}'";

    /// <summary>The column type of a timestamp stored and compared to the millisecond.</summary>
    public const string StampColumn = "timestamptz";

    /// <summary>A SQL literal (quotes included) of the UTC time <paramref name="utc"/> written <c>yyyy-MM-dd HH:mm:ss.fff</c>,
    /// for a <see cref="StampColumn"/>.</summary>
    public static string StampLiteral(string utc) => $"'{utc}+00'";

    /// <summary>The form in which a decimal query parameter reaches the database: the decimal here.</summary>
    public static object SqlDecimalParameter(decimal value) => value;

    /// <summary>The form in which a date query parameter reaches the database: the date here.</summary>
    public static object SqlDateParameter(DateOnly value) => value;

    /// <summary>The name of a dialect that is not this provider's.</summary>
    public const string SqlOtherDialect = "sqlite";

    /// <summary>An alias with upper-case letters as the select list must write it for the database to keep its case.</summary>
    public static string SqlMixedCaseAlias(string alias) => $"\"{alias}\"";

    /// <summary>A statement that is valid to prepare but fails when a row is read.</summary>
    public const string SqlFailsWhenExecuted = "SELECT 1 / (id - id) AS n FROM catalogue_product";

    /// <summary>The data source of a model of sql queries for this provider.</summary>
    public static DataSourceDef SqlDataSource() => new("postgres", "postgresql", null, "KARU_POSTGRES_CONNECTION");

    /// <summary>Statements creating and filling <c>catalogue_brand</c> (Lumina, Nova, Orbit) and <c>sale</c> (4 rows).</summary>
    public static readonly string[] SqlServiceSeed =
    [
        "CREATE TABLE catalogue_brand (id bigserial PRIMARY KEY, name text NOT NULL)",
        "INSERT INTO catalogue_brand (name) VALUES ('Lumina'), ('Nova'), ('Orbit')",
        "CREATE TABLE sale (id bigint PRIMARY KEY, placed date NOT NULL, amount numeric(12,2) NOT NULL, stamp timestamptz NOT NULL, flag boolean NOT NULL, qty bigint NOT NULL)",
        "INSERT INTO sale (id, placed, amount, stamp, flag, qty) VALUES " +
            "(1, '2026-02-28', 10.50, '2026-02-28 23:59:59.999+00', false, 1), " +
            "(2, '2026-03-01', 10.50, '2026-03-01 00:00:00+00', true, 2), " +
            "(3, '2026-03-01', 10.49, '2026-03-01 08:30:00+00', true, 3), " +
            "(4, '2026-03-02', 99.00, '2026-03-02 12:00:00+00', false, 4)",
    ];

    /// <summary>Statements creating and filling <c>catalogue_product</c> (a, 1; b, 2).</summary>
    public static readonly string[] SqlProductSeed =
    [
        "CREATE TABLE catalogue_product (id bigserial PRIMARY KEY, name text, price numeric(12,2))",
        "INSERT INTO catalogue_product (name, price) VALUES ('a', 1), ('b', 2)",
    ];

    /// <summary>Statements creating and filling <c>t</c> (<c>v</c> = a, b).</summary>
    public static readonly string[] SqlSessionSeed =
    [
        "CREATE TABLE t (id bigserial PRIMARY KEY, v text)",
        "INSERT INTO t (v) VALUES ('a'), ('b')",
    ];
}
