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

public enum MigrationFailureKind { ScriptFailed, UnknownScript }

/// <summary>
/// <see cref="MigrationFailureKind.ScriptFailed"/>: the script was rolled back and <c>Message</c> is the database error.
/// <see cref="MigrationFailureKind.UnknownScript"/>: nothing was applied and <c>Message</c> is the full operator message.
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
    public MigrationResult Migrate(string dialectDir, string? databaseFile = null)
    {
        var applied = new List<string>();
        using var connection = provider.Connections.Open();
        connection.Execute(provider.Journal.Create);
        var done = connection.Query<AppliedMigration>(provider.Journal.SelectApplied).Select(a => a.Name).ToHashSet();
        var scripts = ScriptFiles.List(dialectDir);

        // Built from other scripts (design D6): refuse before applying anything.
        if (MigrationStatus.UnknownScripts(done, scripts) is [var unknown, ..])
            return new(applied, new MigrationFailure(unknown,
                MigrationStatus.UnknownScriptMessage(unknown, databaseFile), MigrationFailureKind.UnknownScript));

        foreach (var script in scripts.Where(s => !done.Contains(s.Name)))
        {
            var text = File.ReadAllText(script.Path);
            try
            {
                using var tx = connection.BeginTransaction();
                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = text;
                    cmd.ExecuteNonQuery();
                }
                connection.Execute(provider.Journal.Insert,
                    new { name = script.Name, checksum = Checksum.Of(text), appliedAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") },
                    tx);
                tx.Commit();
            }
            catch (DbException e)
            {
                // Disposing the uncommitted transaction rolled the script back; nothing was journalled.
                return new(applied, new MigrationFailure(script.Name, e.Message));
            }
            applied.Add(script.Name);
        }
        return new(applied, null);
    }
}
