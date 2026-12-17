using System.Data.Common;
using System.Globalization;
using Karu.Data.Platform;

namespace Karu.Data.SqlServer;

/// <summary>The checks that run before a SQL Server database is used, in this order (design D12): the server version,
/// snapshot isolation, then the platform schema guards.</summary>
public static class SqlServerDatabaseChecks
{
    /// <summary>The lowest <c>ProductMajorVersion</c> Karu runs on: SQL Server 2019.</summary>
    internal const int MinimumMajorVersion = 15;

    // Azure SQL Database (5) and Managed Instance (8) report an engine version of 12 but are always current.
    private const string VersionQuery =
        "SELECT CASE WHEN CAST(SERVERPROPERTY('EngineEdition') AS int) IN (5, 8) THEN 2147483647 " +
        "ELSE ISNULL(CAST(SERVERPROPERTY('ProductMajorVersion') AS int), CAST(PARSENAME(CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), 4) AS int)) END;";

    private const string SnapshotQuery = "SELECT snapshot_isolation_state_desc, DB_NAME() FROM sys.databases WHERE name = DB_NAME();";

    /// <summary>The lines of the first failing check; none when the database can be used.</summary>
    /// <param name="dataSourceName">Named in the messages; null says <c>default</c>.</param>
    public static IReadOnlyList<string> Check(DbConnection connection, PlatformNames names, string? dataSourceName = null)
    {
        var source = dataSourceName ?? "default";

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = VersionQuery;
            var major = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (major < MinimumMajorVersion) return [VersionMessage(source, major)];
        }

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = SnapshotQuery;
            using var reader = cmd.ExecuteReader();
            if (reader.Read() && !string.Equals(reader.GetString(0), "ON", StringComparison.OrdinalIgnoreCase))
                return [SnapshotMessage(source, reader.GetString(1))];
        }

        return SqlServerPlatformSchemaGuard.Check(connection, names, source);
    }

    internal static string VersionMessage(string dataSource, int majorVersion) =>
        $"Data source '{dataSource}' runs SQL Server {majorVersion.ToString(CultureInfo.InvariantCulture)}; Karu needs SQL Server 2019 or later.";

    internal static string SnapshotMessage(string dataSource, string database) =>
        $"Data source '{dataSource}': the database does not allow SNAPSHOT isolation, which Karu's reads need. A db_owner can allow it with:\n" +
        $"ALTER DATABASE [{database.Replace("]", "]]")}] SET ALLOW_SNAPSHOT_ISOLATION ON;";
}
