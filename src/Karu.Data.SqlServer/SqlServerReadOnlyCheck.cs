using System.Data.Common;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Karu.Data.SqlServer;

/// <summary>
/// Design D10: the startup check of the login that runs sql queries. SQL Server has no read-only transaction, so the login's
/// permissions are the protection. The check connects as that login, compares its default schema with the application's, and looks
/// for any permission other than connect, read and view. No message holds the connection string or the driver's message.
/// </summary>
internal static partial class SqlServerReadOnlyCheck
{
    private const string Permissions = """
        SELECT TOP (1) s, p FROM (
          SELECT N'server' AS s, N'sysadmin' AS p WHERE IS_SRVROLEMEMBER(N'sysadmin') = 1
          UNION ALL SELECT N'database', permission_name FROM fn_my_permissions(NULL, N'DATABASE')
          UNION ALL SELECT QUOTENAME(sc.name), x.permission_name FROM sys.schemas sc
            CROSS APPLY fn_my_permissions(QUOTENAME(sc.name), N'SCHEMA') x
            WHERE sc.schema_id < 16384 AND sc.name NOT IN (N'sys', N'INFORMATION_SCHEMA', N'guest')
          UNION ALL SELECT QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name), x.permission_name FROM sys.objects o
            CROSS APPLY fn_my_permissions(QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name), N'OBJECT') x
            WHERE o.is_ms_shipped = 0 AND o.type IN ('U', 'V', 'P', 'FN', 'IF', 'TF', 'SN') AND x.subentity_name = N''
        ) w
        WHERE p NOT IN (N'CONNECT', N'SELECT', N'SHOWPLAN', N'REFERENCES') AND p NOT LIKE N'VIEW %'
        ORDER BY CASE s WHEN N'server' THEN 0 WHEN N'database' THEN 1 ELSE 2 END, s, p;
        """;

    private sealed class WriteRow
    {
        public string S { get; set; } = "";
        public string P { get; set; } = "";
    }

    [GeneratedRegex(@"^\[(?<schema>(?:[^\]]|\]\])*)\]\.\[(?<name>(?:[^\]]|\]\])*)\]$")]
    private static partial Regex ObjectName();

    /// <summary>The problems of the read-only login of <paramref name="connections"/>, in check order; the first failing check
    /// is the only one reported, because each one needs the one before it.</summary>
    public static IReadOnlyList<string> Check(SqlServerConnectionFactory connections, string? dataSourceName) =>
        RetryDeadlocks(() => CheckOnce(connections, dataSourceName), e => e is SqlException { Number: DeadlockVictim }, Thread.Sleep);

    /// <summary>SQL Server's error for the victim of a deadlock; the transaction was rolled back and may run again.</summary>
    internal const int DeadlockVictim = 1205;

    /// <summary>How often the check runs before a deadlock is reported.</summary>
    internal const int Attempts = 3;

    /// <summary>
    /// Runs <paramref name="run"/> again when it was a deadlock victim, at most <see cref="Attempts"/> times, waiting a little longer
    /// each time. The check's catalog scan can deadlock with DDL of another session (a migration, a user being created); being
    /// read-only it is safe to run again. Any other failure, and the last deadlock, propagate unchanged.
    /// </summary>
    internal static T RetryDeadlocks<T>(Func<T> run, Func<Exception, bool> isDeadlock, Action<TimeSpan> sleep)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return run();
            }
            catch (Exception error) when (attempt < Attempts && isDeadlock(error))
            {
                sleep(TimeSpan.FromMilliseconds(100 * attempt));
            }
        }
    }

    private static IReadOnlyList<string> CheckOnce(SqlServerConnectionFactory connections, string? dataSourceName)
    {
        var source = dataSourceName ?? "default";
        if (!connections.HasReadOnly)
            return [$"Data source '{source}': readOnlyConnectionEnv has no connection string; sql queries need a login that can only read."];

        DbConnection readOnly;
        try
        {
            readOnly = connections.OpenReadOnlyConnection();
        }
        catch (SqlException error)
        {
            // The driver's message can quote the login: the number only.
            return [$"Data source '{source}': the login of readOnlyConnectionEnv cannot connect (SQL Server error {error.Number})."];
        }

        using (readOnly)
        {
            var readerSchema = readOnly.ExecuteScalar<string>("SELECT SCHEMA_NAME()");
            string? appSchema;
            using (var app = connections.Open()) appSchema = app.ExecuteScalar<string>("SELECT SCHEMA_NAME()");
            if (!string.Equals(readerSchema, appSchema, StringComparison.Ordinal))
            {
                var user = (readOnly.ExecuteScalar<string>("SELECT USER_NAME()") ?? "").Replace("]", "]]", StringComparison.Ordinal);
                var schema = (appSchema ?? "").Replace("]", "]]", StringComparison.Ordinal);
                return [$"Data source '{source}': the read-only login's default schema is '{readerSchema}', but the application's tables are in '{appSchema}'. " +
                        $"Set it with: ALTER USER [{user}] WITH DEFAULT_SCHEMA = [{schema}];"];
            }

            var write = readOnly.QueryFirstOrDefault<WriteRow>(Permissions);
            if (write is not { } found) return [];
            return [$"Data source '{source}': the login of readOnlyConnectionEnv can write ({found.P} on {Securable(found.S, appSchema)}); " +
                    "sql queries need a login that can only read. Give its database user the role db_datareader and nothing else."];
        }
    }

    /// <summary>An object <c>[schema].[name]</c> prints without brackets, as the bare name in the application's schema; the
    /// server, the database and a schema print as the query gives them.</summary>
    private static string Securable(string securable, string? appSchema)
    {
        var match = ObjectName().Match(securable);
        if (!match.Success) return securable;
        var schema = match.Groups["schema"].Value.Replace("]]", "]", StringComparison.Ordinal);
        var name = match.Groups["name"].Value.Replace("]]", "]", StringComparison.Ordinal);
        return string.Equals(schema, appSchema, StringComparison.Ordinal) ? name : schema + "." + name;
    }
}
