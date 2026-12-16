using Karu.Data.Dialect;
using Karu.Data.PostgreSql;

namespace Karu.Tests;

/// <summary>
/// The literals and small SQL builders in which the provider test projects differ. Every member holds this provider's
/// value; the same member exists in each provider project. Topic members live in <c>Dialect.&lt;Topic&gt;.cs</c>.
/// </summary>
internal static partial class Dialect
{
    /// <summary>The data-source name of the provider.</summary>
    public const string Name = "postgresql";

    /// <summary>The folder of this project's golden files.</summary>
    public static string GoldenDir => Path.Combine(TestSupport.RepoRoot(), "tests", "Karu.Data.PostgreSql.Tests", "golden");

    /// <summary>The golden file name of <paramref name="stem"/>: <c>&lt;stem&gt;.postgresql.sql</c>.</summary>
    public static string GoldenFile(string stem) => stem + ".postgresql.sql";

    /// <summary>A provider that needs no server, for tests of generated SQL.</summary>
    public static IDialectProvider OfflineProvider() => new PostgreSqlProvider(null);

    /// <summary>The column definition of a generated 64-bit primary key named <c>id</c>.</summary>
    public const string IdColumn = "BIGSERIAL PRIMARY KEY";

    /// <summary>The column type of a UTC timestamp.</summary>
    public const string TimestampColumn = "TIMESTAMPTZ";

    /// <summary>SQL that makes the next generated id of <paramref name="table"/> follow <paramref name="lastId"/> after explicit ids
    /// were inserted (<c>setval</c> of the table's id sequence).</summary>
    public static string ResetIdentity(string table, long lastId) =>
        $"SELECT setval(pg_get_serial_sequence('{table}','id'), {lastId});";

    /// <summary>SQL that makes the next generated id of <paramref name="table"/> <paramref name="value"/> + 1.</summary>
    public static string SetNextId(string table, long value) =>
        $"SELECT setval(pg_get_serial_sequence('{table}','id'), {value});";

    /// <summary>SQL for a trigger (and its function <c>&lt;name&gt;_fn</c>) that fails with <paramref name="message"/> before
    /// <paramref name="events"/> (one of INSERT, UPDATE, DELETE) on <paramref name="table"/>, only for rows where
    /// <paramref name="when"/> (an expression over <c>NEW.</c> columns) holds, or for every row when null.</summary>
    public static string FailingTrigger(string name, string table, string message, string? when = null, string events = "INSERT")
    {
        var row = events == "DELETE" ? "OLD" : "NEW";
        var raise = $"RAISE EXCEPTION '{message.Replace("'", "''")}';";
        var body = when is null ? raise : $"IF {when} THEN {raise} END IF;";
        return $"CREATE FUNCTION {name}_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN {body} RETURN {row}; END; $$; " +
               $"CREATE TRIGGER {name} BEFORE {events} ON {table} FOR EACH ROW EXECUTE FUNCTION {name}_fn();";
    }

    /// <summary>SQL that removes the trigger and function made by <see cref="FailingTrigger"/>.</summary>
    public static string DropTrigger(string name, string table) =>
        $"DROP TRIGGER IF EXISTS {name} ON {table}; DROP FUNCTION IF EXISTS {name}_fn();";
}
