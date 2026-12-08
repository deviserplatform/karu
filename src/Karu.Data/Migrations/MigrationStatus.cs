using System.Data.Common;
using System.Net.Sockets;
using Dapper;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Migrations;

public enum MigrationProblemKind { MissingDatabase, PendingScript, ChangedChecksum, SnapshotMismatch, UnknownScript, SnapshotFormat, Unreachable, MappedSchema, PlatformSchema }

public sealed record MigrationProblem(MigrationProblemKind Kind, string Message);

/// <summary>Startup drift check (spec: Startup refuses to serve on drift). Never creates the database.</summary>
public static class MigrationStatus
{
    /// <param name="databaseFile">File checked for existence before any connection is opened; null skips the check.</param>
    /// <param name="dialectDir">migrations/&lt;dialect&gt; folder.</param>
    /// <param name="snapshotPath">migrations/model-snapshot.json; a missing file counts as an empty snapshot.</param>
    /// <param name="current">The snapshot computed from the metamodel.</param>
    /// <param name="dataSourceName">Named in the <see cref="MigrationProblemKind.Unreachable"/> message; null says default.</param>
    /// <param name="model">When given and it has mapped entities, the connected data source is checked against them
    /// (<see cref="MappedSchemaCheck"/>); every error becomes a <see cref="MigrationProblemKind.MappedSchema"/> problem.</param>
    /// <param name="findings">Receives the warnings and notes of that check (the runtime logs them).</param>
    /// <remarks>
    /// A missing migrations folder is no scripts and, for a model without managed entities, an empty snapshot (D14).
    /// Design D7: the connection is opened first; when it cannot be opened the single problem is
    /// <see cref="MigrationProblemKind.Unreachable"/> and the journal checks are skipped (the snapshot check still runs).
    /// </remarks>
    public static IReadOnlyList<MigrationProblem> Check(
        IDialectProvider provider, string? databaseFile, string dialectDir, string snapshotPath, ModelSnapshot current,
        string? dataSourceName = null, AppModel? model = null, ICollection<MappedSchemaFinding>? findings = null)
    {
        var problems = new List<MigrationProblem>();
        var scripts = ScriptFiles.List(dialectDir);

        if (databaseFile is not null && !File.Exists(databaseFile))
        {
            problems.Add(new(MigrationProblemKind.MissingDatabase, $"Database file '{databaseFile}' does not exist; run `karu migrate`."));
        }
        else if (TryOpen(provider, dataSourceName, out var connection, out var unreachable) is false)
        {
            problems.Add(new(MigrationProblemKind.Unreachable, unreachable!));
        }
        else
        {
            Dictionary<string, string> journal;
            using (connection)
            {
                // Design D5 (add-platform-schema): a second platform history is refused before anything else is read.
                foreach (var line in provider.CheckPlatformSchema(connection!, dataSourceName))
                    problems.Add(new(MigrationProblemKind.PlatformSchema, line));
                journal = ReadJournal(provider, connection!);
                if (model is not null) CheckMapped(provider, connection!, model, dataSourceName, problems, findings);
            }
            foreach (var name in UnknownScripts(journal.Keys, scripts))
                problems.Add(new(MigrationProblemKind.UnknownScript, UnknownScriptMessage(name, databaseFile, provider.Name)));
            foreach (var s in scripts)
            {
                if (!journal.TryGetValue(s.Name, out var recorded))
                    problems.Add(new(MigrationProblemKind.PendingScript, $"Migration {s.Name} has not been applied; run `karu migrate`."));
                else if (recorded != Checksum.OfFile(s.Path))
                    problems.Add(new(MigrationProblemKind.ChangedChecksum, $"Migration {s.Name} was changed after it was applied (checksum differs)."));
            }
        }

        var stored = File.Exists(snapshotPath) ? File.ReadAllText(snapshotPath).Replace("\r\n", "\n") : ModelSnapshot.Empty.ToJson();
        if (StoredFormatVersion(stored) is { } version && version != ModelSnapshot.FormatVersion)
            problems.Add(new(MigrationProblemKind.SnapshotFormat, SnapshotFormatException.Text(version)));
        else if (stored != current.ToJson())
            problems.Add(new(MigrationProblemKind.SnapshotMismatch, "The model differs from migrations/model-snapshot.json; run `karu migrations add`."));

        return problems;
    }

    private static void CheckMapped(IDialectProvider provider, DbConnection connection, AppModel model, string? dataSourceName,
        List<MigrationProblem> problems, ICollection<MappedSchemaFinding>? findings)
    {
        if (!model.Entities.Any(e => e.IsMapped)) return;
        IReadOnlyList<MappedSchemaFinding> found;
        try
        {
            found = MappedSchemaCheck.Check(model, provider, connection, provider.Name);
        }
        catch (DbException)
        {
            // Driver messages may hold connection details: say only which data source.
            problems.Add(new(MigrationProblemKind.MappedSchema,
                $"The mapped tables could not be read from data source '{dataSourceName ?? "default"}'."));
            return;
        }
        foreach (var f in found)
        {
            if (f.Severity == MappedSchemaSeverity.Error) problems.Add(new(MigrationProblemKind.MappedSchema, f.ToString()));
            else findings?.Add(f);
        }
    }

    /// <summary>Journalled names with no script file in the dialect folder, in ordinal order.</summary>
    internal static IReadOnlyList<string> UnknownScripts(IEnumerable<string> journalled, IReadOnlyList<ScriptFile> scripts)
    {
        var present = scripts.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        return journalled.Where(n => !present.Contains(n)).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Design D6: the database was built from scripts this folder no longer holds (SQLite wording).</summary>
    public static string UnknownScriptMessage(string script, string? databaseFile) =>
        UnknownScriptMessage(script, databaseFile, "sqlite");

    /// <summary>
    /// Design D7: as <see cref="UnknownScriptMessage(string, string?)"/> with the dialect's way to rebuild the database:
    /// sqlite deletes the file; every other dialect (postgresql) drops and recreates the database.
    /// </summary>
    public static string UnknownScriptMessage(string script, string? databaseFile, string dialect) =>
        $"Migration {script} is recorded in the database but is not in the migrations folder: this database was built from other migration scripts; in development " +
        (dialect == "sqlite"
            ? $"delete {databaseFile ?? "the database file"} and run `karu migrate`."
            : "drop and recreate the database and run `karu migrate`.");

    /// <summary>Design D7: <c>Data source '&lt;name&gt;' cannot be reached: &lt;driver message&gt;</c> (never the connection string).</summary>
    public static string UnreachableMessage(string? dataSourceName, Exception error) =>
        $"Data source '{dataSourceName ?? "default"}' cannot be reached: {error.Message}";

    /// <summary>Opens a connection; a failure to open (server down, refused login, no connection string) is reported, not thrown.</summary>
    public static bool TryOpen(IDialectProvider provider, string? dataSourceName, out DbConnection? connection, out string? unreachable)
    {
        try
        {
            connection = provider.Connections.Open();
            unreachable = null;
            return true;
        }
        catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException)
        {
            connection = null;
            unreachable = UnreachableMessage(dataSourceName, e);
            return false;
        }
    }

    /// <summary>The snapshot's formatVersion, or null when the text is not a readable snapshot (a plain mismatch).</summary>
    private static int? StoredFormatVersion(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.TryGetProperty("formatVersion", out var v) && v.TryGetInt32(out var n) ? n : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> ReadJournal(IDialectProvider provider, DbConnection connection)
    {
        try
        {
            return connection.Query<AppliedMigration>(provider.Journal.SelectApplied).ToDictionary(a => a.Name, a => a.Checksum);
        }
        catch (DbException)
        {
            return []; // no journal table yet: nothing applied
        }
    }
}
