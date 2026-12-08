using System.Data.Common;
using Karu.Data.Platform;

namespace Karu.Data.PostgreSql;

/// <summary>
/// Design D5 (add-platform-schema): refuses a start or a migrate when a platform schema is set and either (amended
/// during apply) unqualified <c>CREATE TABLE</c> would land in the platform schema once it exists, so application and
/// platform tables would share it, or the connection's <c>current_schema()</c> differs from it and already holds a
/// platform table or journal (a second platform history). Only the search_path and the current schema are inspected.
/// </summary>
public static class PlatformSchemaGuard
{
    /// <summary>The fixed catalog query; <c>@names</c> is <see cref="PlatformNames.All"/>.</summary>
    internal const string CatalogQuery =
        "SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
        "WHERE n.nspname = current_schema() AND c.relkind IN ('r', 'p') AND c.relname = ANY(@names) " +
        "ORDER BY c.relname;";

    private const string ConfiguredJournalQuery =
        "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
        "WHERE n.nspname = @schema AND c.relkind IN ('r', 'p') AND c.relname = @name;";

    /// <summary>
    /// The refusal as one multi-line message, or an empty list when there is nothing to refuse. Returns an empty list
    /// without opening a command when <paramref name="names"/> has no schema.
    /// </summary>
    /// <param name="dataSourceName">Named in the message; null says <c>default</c>.</param>
    public static IReadOnlyList<string> Check(DbConnection connection, PlatformNames names, string? dataSourceName = null)
    {
        if (names.Schema is not { } schema) return [];
        var source = dataSourceName ?? "default";

        if (SharedWithApplication(connection, schema, source) is { } shared) return [shared];

        var current = Scalar(connection, "SELECT current_schema()") as string;
        if (current is null || string.Equals(current, schema, StringComparison.Ordinal)) return [];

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
            "Move them before starting (one transaction, with the runtime stopped):",
            $"  CREATE SCHEMA IF NOT EXISTS {PostgreSqlPlatformMigrationProvider.QuoteIdentifier(schema)};",
        };
        lines.AddRange(found.Select(table =>
            $"  ALTER TABLE {PostgreSqlPlatformMigrationProvider.QuoteIdentifier(current)}.{PostgreSqlPlatformMigrationProvider.QuoteIdentifier(table)} " +
            $"SET SCHEMA {PostgreSqlPlatformMigrationProvider.QuoteIdentifier(schema)};"));
        lines.Add("or remove platformSchema to keep them where they are.");
        return [string.Join("\n", lines)];
    }

    /// <summary>
    /// The refusal when unqualified <c>CREATE TABLE</c> on this connection would land in the platform schema once it
    /// exists: the first search_path entry that names an existing schema, or the platform schema itself, is the platform
    /// schema. This also catches <c>"$user"</c> resolving to a role named like the platform schema, which only takes
    /// effect after the platform schema has been created (amended D5).
    /// </summary>
    private static string? SharedWithApplication(DbConnection connection, string schema, string source)
    {
        string user, searchPath;
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT current_user, current_setting('search_path');";
            using var reader = cmd.ExecuteReader();
            reader.Read();
            user = reader.GetString(0);
            searchPath = reader.GetString(1);
        }

        foreach (var entry in SearchPathEntries(searchPath))
        {
            var viaUser = entry == "$user";
            var name = viaUser ? user : entry;
            var exists = string.Equals(name, schema, StringComparison.Ordinal) ||
                Convert.ToInt64(Scalar(connection, "SELECT count(*) FROM pg_namespace WHERE nspname = @name;", ("name", name))) > 0;
            if (!exists) continue;
            if (!string.Equals(name, schema, StringComparison.Ordinal)) return null;

            var how = viaUser ? $"the search_path is {searchPath}, and \"$user\" is the role '{user}'" : $"the search_path is {searchPath}";
            var example = schema.Length + "_platform".Length <= 63 ? $", for example '{schema}_platform'" : "";
            return $"platformSchema '{schema}' of data source '{source}' would also hold the application's tables: {how}.\n" +
                $"Choose another platformSchema{example}, or give the role a search_path that does not resolve to '{schema}'.";
        }
        return null;
    }

    /// <summary>Splits a search_path setting into schema names, unquoting <c>"..."</c> entries (<c>""</c> is one quote).</summary>
    internal static List<string> SearchPathEntries(string searchPath)
    {
        var entries = new List<string>();
        var i = 0;
        while (i < searchPath.Length)
        {
            while (i < searchPath.Length && (searchPath[i] == ' ' || searchPath[i] == ',')) i++;
            if (i >= searchPath.Length) break;
            var name = new System.Text.StringBuilder();
            if (searchPath[i] == '"')
            {
                i++;
                while (i < searchPath.Length)
                {
                    if (searchPath[i] == '"')
                    {
                        if (i + 1 < searchPath.Length && searchPath[i + 1] == '"') { name.Append('"'); i += 2; continue; }
                        i++;
                        break;
                    }
                    name.Append(searchPath[i++]);
                }
            }
            else
            {
                while (i < searchPath.Length && searchPath[i] != ',') name.Append(searchPath[i++]);
                entries.Add(name.ToString().Trim().ToLowerInvariant()); // unquoted names fold to lower case
                continue;
            }
            while (i < searchPath.Length && searchPath[i] != ',') i++;
            entries.Add(name.ToString().Trim());
        }
        return entries;
    }

    private static List<string> FoundInCurrentSchema(DbConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = CatalogQuery;
        var p = cmd.CreateParameter();
        p.ParameterName = "names";
        p.Value = PlatformNames.All.ToArray();
        cmd.Parameters.Add(p);
        var found = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) found.Add(reader.GetString(0));
        return found;
    }

    private static object? Scalar(DbConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value;
            cmd.Parameters.Add(p);
        }
        return cmd.ExecuteScalar();
    }
}
