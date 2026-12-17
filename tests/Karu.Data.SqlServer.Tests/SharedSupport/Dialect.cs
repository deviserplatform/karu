using Karu.Data.Dialect;
using Karu.Data.SqlServer;

namespace Karu.Tests;

/// <summary>
/// The literals and small SQL builders in which the provider test projects differ. Every member holds this provider's
/// value; the same member exists in each provider project. Topic members live in <c>Dialect.&lt;Topic&gt;.cs</c>.
/// </summary>
internal static partial class Dialect
{
    /// <summary>The data-source name of the provider.</summary>
    public const string Name = "sqlserver";

    /// <summary>The folder of this project's golden files.</summary>
    public static string GoldenDir => Path.Combine(TestSupport.RepoRoot(), "tests", "Karu.Data.SqlServer.Tests", "golden");

    /// <summary>The golden file name of <paramref name="stem"/>: <c>&lt;stem&gt;.sqlserver.sql</c>.</summary>
    public static string GoldenFile(string stem) => stem + ".sqlserver.sql";

    /// <summary>A provider that needs no server, for tests of generated SQL.</summary>
    public static IDialectProvider OfflineProvider() => new SqlServerProvider(null);

    /// <summary>The column definition of a generated 64-bit primary key named <c>id</c>.</summary>
    public const string IdColumn = "bigint IDENTITY(1,1) PRIMARY KEY";

    /// <summary>The column type of a UTC timestamp.</summary>
    public const string TimestampColumn = "datetimeoffset(3)";

    /// <summary>SQL that makes the next generated id of <paramref name="table"/> <paramref name="lastId"/> + 1 after explicit ids
    /// were inserted. <c>DBCC CHECKIDENT ... RESEED n</c> makes the next id n + 1 only once the identity has been used; on a
    /// table that never generated an id (<c>last_value</c> null) the next id is n, so the value is raised by one there.</summary>
    public static string ResetIdentity(string table, long lastId) => SetNextId(table, lastId);

    /// <summary>SQL that makes the next generated id of <paramref name="table"/> <paramref name="value"/> + 1.</summary>
    public static string SetNextId(string table, long value) =>
        $"IF (SELECT last_value FROM sys.identity_columns WHERE object_id = OBJECT_ID('{table}')) IS NULL " +
        $"DBCC CHECKIDENT ('{table}', RESEED, {value + 1}) WITH NO_INFOMSGS; " +
        $"ELSE DBCC CHECKIDENT ('{table}', RESEED, {value}) WITH NO_INFOMSGS;";

    /// <summary>SQL for an AFTER trigger that fails with <paramref name="message"/> on <paramref name="events"/> (one of INSERT,
    /// UPDATE, DELETE) of <paramref name="table"/>, only for rows where <paramref name="when"/> (an expression over the
    /// <c>inserted</c> columns, qualified by the alias <c>i</c>) holds, or for every row when null. THROW rolls the statement back.</summary>
    public static string FailingTrigger(string name, string table, string message, string? when = null, string events = "INSERT")
    {
        var rows = events == "DELETE" ? "deleted" : "inserted";
        var throwSql = $"THROW 50000, '{message.Replace("'", "''")}', 1;";
        var body = when is null
            ? throwSql
            : $"IF EXISTS (SELECT 1 FROM {rows} AS i WHERE {when.Replace("NEW.", "i.").Replace("OLD.", "i.")}) BEGIN {throwSql} END";
        return $"CREATE TRIGGER {name} ON {table} AFTER {events} AS BEGIN SET NOCOUNT ON; {body} END;";
    }

    /// <summary>SQL that removes the trigger made by <see cref="FailingTrigger"/>.</summary>
    public static string DropTrigger(string name, string table) => $"DROP TRIGGER IF EXISTS {name};";
}
