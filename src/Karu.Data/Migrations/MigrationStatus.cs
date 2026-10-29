using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;

namespace Karu.Data.Migrations;

public enum MigrationProblemKind { MissingDatabase, PendingScript, ChangedChecksum, SnapshotMismatch, UnknownScript, SnapshotFormat }

public sealed record MigrationProblem(MigrationProblemKind Kind, string Message);

/// <summary>Startup drift check (spec: Startup refuses to serve on drift). Never creates the database.</summary>
public static class MigrationStatus
{
    /// <param name="databaseFile">File checked for existence before any connection is opened; null skips the check.</param>
    /// <param name="dialectDir">migrations/&lt;dialect&gt; folder.</param>
    /// <param name="snapshotPath">migrations/model-snapshot.json; a missing file counts as an empty snapshot.</param>
    /// <param name="current">The snapshot computed from the metamodel.</param>
    public static IReadOnlyList<MigrationProblem> Check(
        IDialectProvider provider, string? databaseFile, string dialectDir, string snapshotPath, ModelSnapshot current)
    {
        var problems = new List<MigrationProblem>();
        var scripts = ScriptFiles.List(dialectDir);

        if (databaseFile is not null && !File.Exists(databaseFile))
        {
            problems.Add(new(MigrationProblemKind.MissingDatabase, $"Database file '{databaseFile}' does not exist; run `karu migrate`."));
        }
        else
        {
            var journal = ReadJournal(provider);
            foreach (var name in UnknownScripts(journal.Keys, scripts))
                problems.Add(new(MigrationProblemKind.UnknownScript, UnknownScriptMessage(name, databaseFile)));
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

    /// <summary>Journalled names with no script file in the dialect folder, in ordinal order.</summary>
    internal static IReadOnlyList<string> UnknownScripts(IEnumerable<string> journalled, IReadOnlyList<ScriptFile> scripts)
    {
        var present = scripts.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        return journalled.Where(n => !present.Contains(n)).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Design D6: the database was built from scripts this folder no longer holds.</summary>
    public static string UnknownScriptMessage(string script, string? databaseFile) =>
        $"Migration {script} is recorded in the database but is not in the migrations folder: this database was built from other migration scripts; in development delete {databaseFile ?? "the database file"} and run `karu migrate`.";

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

    private static Dictionary<string, string> ReadJournal(IDialectProvider provider)
    {
        using var connection = provider.Connections.Open();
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
