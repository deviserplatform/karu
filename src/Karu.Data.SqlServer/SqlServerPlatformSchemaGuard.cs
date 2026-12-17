using System.Data.Common;
using Karu.Data.Platform;

namespace Karu.Data.SqlServer;

/// <summary>
/// Design D13 (add-sqlserver-provider): refuses a start or a migrate when a platform schema is set and either it is the
/// connection's default schema, so application and platform tables would share it, or the default schema differs from it and
/// already holds a platform table or journal (a second platform history). Does nothing without a platform schema.
/// </summary>
public static class SqlServerPlatformSchemaGuard
{
    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    /// <summary>The fixed catalog query over <see cref="PlatformNames.All"/> (<c>@n0 … @n17</c>), in binary name order.</summary>
    internal static string CatalogQuery { get; } =
        "SELECT t.name FROM sys.tables t WHERE t.schema_id = SCHEMA_ID() AND t.name IN (" +
        string.Join(", ", PlatformNames.All.Select((_, i) => "@n" + i)) + ") ORDER BY t.name COLLATE Latin1_General_100_BIN2;";

    private const string ConfiguredJournalQuery =
        "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(@schema) AND name = @name;";

    /// <summary>The refusal as one multi-line message, or an empty list when there is nothing to refuse. Returns an empty list
    /// without opening a command when <paramref name="names"/> has no schema.</summary>
    /// <param name="dataSourceName">Named in the message; null says <c>default</c>.</param>
    public static IReadOnlyList<string> Check(DbConnection connection, PlatformNames names, string? dataSourceName = null)
    {
        if (names.Schema is not { } schema) return [];
        var source = dataSourceName ?? "default";

        // The collation of the database decides whether two schema names are the same.
        if (Convert.ToInt32(Scalar(connection, "SELECT CASE WHEN SCHEMA_NAME() = @schema THEN 1 ELSE 0 END;", ("schema", schema))) == 1)
        {
            var example = schema.Length + "_platform".Length <= 63 ? $", for example '{schema}_platform'" : "";
            return [$"platformSchema '{schema}' of data source '{source}' would also hold the application's tables: it is the default schema of the connection's user.\n" +
                $"Choose another platformSchema{example}, or give the user another default schema."];
        }

        var current = Scalar(connection, "SELECT SCHEMA_NAME();") as string;
        if (current is null) return [];

        var found = FoundInCurrentSchema(connection);
        if (found.Count == 0) return [];

        if (Convert.ToInt64(Scalar(connection, ConfiguredJournalQuery, ("schema", schema), ("name", PlatformNames.PlatformJournal))) > 0)
        {
            return [
                $"platform history exists in both schema '{current}' and schema '{schema}': data source '{source}' sets platformSchema '{schema}', " +
                $"and schema '{schema}' already holds {PlatformNames.PlatformJournal}.\n" +
                "Merging the two histories is a manual decision; no steps are given."];
        }

        var lines = new List<string>
        {
            $"platform tables exist in schema '{current}', but data source '{source}' sets platformSchema '{schema}'.",
            "Move them before starting (one batch, with the runtime stopped):",
            $"  IF SCHEMA_ID(N'{schema.Replace("'", "''")}') IS NULL EXEC(N'CREATE SCHEMA {Quote(schema).Replace("'", "''")}');",
        };
        lines.AddRange(found.Select(table => $"  ALTER SCHEMA {Quote(schema)} TRANSFER {Quote(current)}.{Quote(table)};"));
        lines.Add("or remove platformSchema to keep them where they are.");
        return [string.Join("\n", lines)];
    }

    private static List<string> FoundInCurrentSchema(DbConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = CatalogQuery;
        for (var i = 0; i < PlatformNames.All.Count; i++) Add(cmd, "n" + i, PlatformNames.All[i]);
        var found = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) found.Add(reader.GetString(0));
        return found;
    }

    private static void Add(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = "@" + name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    private static object? Scalar(DbConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) Add(cmd, name, value);
        return cmd.ExecuteScalar();
    }
}
