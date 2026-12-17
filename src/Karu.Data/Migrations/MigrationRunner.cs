using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;

namespace Karu.Data.Migrations;

public sealed class AppliedMigration
{
    public string Name { get; set; } = "";
    public string Checksum { get; set; } = "";
    public string AppliedAt { get; set; } = "";
}

public enum MigrationFailureKind { ScriptFailed, UnknownScript, Unreachable, Unreviewed, PlatformSchema }

/// <summary>
/// <see cref="MigrationFailureKind.ScriptFailed"/>: the script was rolled back and <c>Message</c> is the database error,
/// or <see cref="MigrationRunner.BrokenReferencesMessage"/> when the foreign-key check before commit found a violation.
/// <see cref="MigrationFailureKind.UnknownScript"/>: nothing was applied and <c>Message</c> is the full operator message.
/// <see cref="MigrationFailureKind.Unreachable"/>: the connection could not be opened; <c>Script</c> is empty and
/// <c>Message</c> is the full operator message (<see cref="MigrationStatus.UnreachableMessage"/>).
/// <see cref="MigrationFailureKind.Unreviewed"/>: nothing was applied; <c>Script</c> is the first pending script with
/// review placeholders and <c>Message</c> is the full operator message, one line per such script
/// (<see cref="MigrationRunner.UnreviewedMessage"/>), joined by <c>\n</c>.
/// <see cref="MigrationFailureKind.PlatformSchema"/>: nothing was written (design D5); <c>Script</c> is empty and
/// <c>Message</c> is the full refusal text.
/// </summary>
public sealed record MigrationFailure(string Script, string Message, MigrationFailureKind Kind = MigrationFailureKind.ScriptFailed);

public sealed record MigrationResult(IReadOnlyList<string> Applied, MigrationFailure? Failure)
{
    public bool Succeeded => Failure is null;
}

/// <summary>Applies pending scripts in numeric order, one transaction per script together with its journal row.</summary>
public sealed class MigrationRunner(IDialectProvider provider)
{
    /// <param name="databaseFile">Named in the message when the journal lists an unknown script; null says "the database file".</param>
    /// <param name="dataSourceName">Named in the message when the connection cannot be opened; null says default.</param>
    /// <param name="mappedOnly">The model has only mapped entities (<see cref="MappedEntities.OnlyMapped"/>): with no scripts
    /// nothing is applied and no journal is created (design D14).</param>
    public MigrationResult Migrate(string dialectDir, string? databaseFile = null, string? dataSourceName = null, bool mappedOnly = false)
    {
        var applied = new List<string>();
        if (!MigrationStatus.TryOpen(provider, dataSourceName, out var opened, out var unreachable))
            return new(applied, new MigrationFailure("", unreachable!, MigrationFailureKind.Unreachable));
        using var connection = opened!;
        // Design D5 (add-platform-schema): refuse a second platform history before touching the journal.
        if (provider.CheckPlatformSchema(connection, dataSourceName) is { Count: > 0 } refusal)
            return new(applied, new MigrationFailure("", string.Join("\n", refusal), MigrationFailureKind.PlatformSchema));
        if (mappedOnly && ScriptFiles.List(dialectDir).Count == 0) return new(applied, null);
        connection.Execute(provider.Journal.Create);
        var done = connection.Query<AppliedMigration>(provider.Journal.SelectApplied).Select(a => a.Name).ToHashSet();
        var scripts = ScriptFiles.List(dialectDir);

        // Built from other scripts (design D6): refuse before applying anything.
        if (MigrationStatus.UnknownScripts(done, scripts) is [var unknown, ..])
            return new(applied, new MigrationFailure(unknown,
                MigrationStatus.UnknownScriptMessage(unknown, databaseFile, provider.Name), MigrationFailureKind.UnknownScript));

        // Design D10: a pending script that still holds review placeholders stops the run before anything is applied.
        var pending = scripts.Where(s => !done.Contains(s.Name)).Select(s => (s.Name, Text: File.ReadAllText(s.Path))).ToList();
        var unreviewed = pending.Select(p => (p.Name, Lines: ReviewPlaceholder.Find(p.Text))).Where(p => p.Lines.Count > 0).ToList();
        if (unreviewed.Count > 0)
            return new(applied, new MigrationFailure(unreviewed[0].Name,
                string.Join("\n", unreviewed.Select(u => UnreviewedMessage(u.Name, u.Lines))), MigrationFailureKind.Unreviewed));

        var session = provider.MigrationSession;
        foreach (var (name, text) in pending)
        {
            try
            {
                var batches = session.Batches(text);
                if (session.BeforeScript is { } before) connection.Execute(before);
                using var tx = connection.BeginTransaction();
                try
                {
                    foreach (var batch in batches)
                    {
                        using var cmd = connection.CreateCommand();
                        cmd.Transaction = tx;
                        cmd.CommandText = batch;
                        cmd.ExecuteNonQuery();
                    }
                }
                catch
                {
                    // Roll back before reporting: a failing batch can leave the transaction open (SQL Server).
                    RollbackQuietly(tx);
                    throw;
                }
                if (session.ForeignKeyCheck is { } check && BrokenReferences(connection, tx, check) is { Count: > 0 } broken)
                {
                    tx.Rollback();
                    return new(applied, new MigrationFailure(name, BrokenReferencesMessage(broken)));
                }
                connection.Execute(provider.Journal.Insert,
                    new { name, checksum = Checksum.Of(text), appliedAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") },
                    tx);
                tx.Commit();
            }
            catch (DbException e)
            {
                // Disposing the uncommitted transaction rolled the script back; nothing was journalled.
                return new(applied, new MigrationFailure(name, e.Message));
            }
            catch (MigrationScriptException e)
            {
                return new(applied, new MigrationFailure(name, $"Migration {name} {e.Message}"));
            }
            finally
            {
                if (session.AfterScript is { } after) connection.Execute(after);
            }
            applied.Add(name);
        }
        return new(applied, null);
    }

    private static void RollbackQuietly(DbTransaction tx)
    {
        try { tx.Rollback(); }
        catch (Exception e) when (e is InvalidOperationException or DbException) { /* already rolled back or zombied */ }
    }

    /// <summary>
    /// <c>Migration 0002_alter_product.sql still has review placeholders on lines 9, 14: replace each karu_review(...)
    /// call with SQL, then run `karu migrate` again.</c> ("on line 9" for a single line).
    /// </summary>
    public static string UnreviewedMessage(string script, IReadOnlyList<int> lines) =>
        $"Migration {script} still has review placeholders on {(lines.Count == 1 ? "line" : "lines")} {string.Join(", ", lines)}: " +
        $"replace each {ReviewPlaceholder.Name}(...) call with SQL, then run `karu migrate` again.";

    /// <summary>
    /// <c>references without a target in catalogue_product (rows 3, 7)</c>, one group per table in first-seen order joined
    /// by <c>", in "</c>; "(row 3)" for a single row.
    /// </summary>
    public static string BrokenReferencesMessage(IReadOnlyList<(string Table, long? Row)> broken) =>
        "references without a target in " + string.Join(", in ", broken
            .GroupBy(b => b.Table)
            .Select(g =>
            {
                var rows = g.Where(b => b.Row is not null).Select(b => b.Row!.Value).Distinct().ToList();
                return rows.Count == 0 ? g.Key : $"{g.Key} ({(rows.Count == 1 ? "row" : "rows")} {string.Join(", ", rows)})";
            }));

    // Each row is (table, rowid, parent, fkid); rowid is NULL for a WITHOUT ROWID table.
    private static List<(string Table, long? Row)> BrokenReferences(DbConnection connection, DbTransaction tx, string check)
    {
        var broken = new List<(string, long?)>();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = check;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            broken.Add((reader.GetString(0), reader.IsDBNull(1) ? null : Convert.ToInt64(reader.GetValue(1))));
        return broken;
    }
}
