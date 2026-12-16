using Karu.Data.Dialect;
using Karu.Data.Sqlite;

namespace Karu.Tests;

/// <summary>
/// The literals and small SQL builders in which the provider test projects differ. Every member holds this provider's
/// value; the same member exists in each provider project. Topic members live in <c>Dialect.&lt;Topic&gt;.cs</c>.
/// </summary>
internal static partial class Dialect
{
    /// <summary>The data-source name of the provider.</summary>
    public const string Name = "sqlite";

    /// <summary>The folder of this project's golden files.</summary>
    public static string GoldenDir => Path.Combine(TestSupport.RepoRoot(), "tests", "Karu.Data.Sqlite.Tests", "golden");

    /// <summary>The golden file name of <paramref name="stem"/>: <c>&lt;stem&gt;.sqlite.sql</c>.</summary>
    public static string GoldenFile(string stem) => stem + ".sqlite.sql";

    /// <summary>A provider that needs no server, for tests of generated SQL.</summary>
    public static IDialectProvider OfflineProvider() =>
        new SqliteProvider(Path.Combine(Path.GetTempPath(), $"karu-offline-{Guid.NewGuid():N}.db"));

    /// <summary>The column definition of a generated 64-bit primary key named <c>id</c>.</summary>
    public const string IdColumn = "INTEGER PRIMARY KEY";

    /// <summary>The column type of a UTC timestamp.</summary>
    public const string TimestampColumn = "TEXT";

    /// <summary>SQL that makes the next generated id of <paramref name="table"/> follow <paramref name="lastId"/> after explicit ids
    /// were inserted; empty here, because SQLite takes max(rowid)+1.</summary>
    public static string ResetIdentity(string table, long lastId) => "";

    /// <summary>SQL that makes the next generated id of <paramref name="table"/> <paramref name="value"/> + 1. Here it writes
    /// <c>sqlite_sequence</c>, so the table must be an AUTOINCREMENT one (the platform tables).</summary>
    public static string SetNextId(string table, long value) =>
        $"DELETE FROM sqlite_sequence WHERE name='{table}'; INSERT INTO sqlite_sequence(name, seq) VALUES ('{table}', {value});";

    /// <summary>SQL for a trigger that fails with <paramref name="message"/> before <paramref name="events"/> (one of
    /// INSERT, UPDATE, DELETE) on <paramref name="table"/>, only for rows where <paramref name="when"/> (an expression over
    /// <c>NEW.</c> columns) holds, or for every row when null.</summary>
    public static string FailingTrigger(string name, string table, string message, string? when = null, string events = "INSERT") =>
        $"CREATE TRIGGER {name} BEFORE {events} ON {table}{(when is null ? "" : " WHEN " + when)} " +
        $"BEGIN SELECT RAISE(ABORT,'{message.Replace("'", "''")}'); END;";

    /// <summary>SQL that removes the trigger made by <see cref="FailingTrigger"/>.</summary>
    public static string DropTrigger(string name, string table) => $"DROP TRIGGER IF EXISTS {name};";
}
