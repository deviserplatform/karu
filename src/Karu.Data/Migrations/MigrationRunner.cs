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

public sealed record MigrationFailure(string Script, string Message);

public sealed record MigrationResult(IReadOnlyList<string> Applied, MigrationFailure? Failure)
{
    public bool Succeeded => Failure is null;
}

/// <summary>Applies pending scripts in numeric order, one transaction per script together with its journal row.</summary>
public sealed class MigrationRunner(IDialectProvider provider)
{
    public MigrationResult Migrate(string dialectDir)
    {
        var applied = new List<string>();
        using var connection = provider.Connections.Open();
        connection.Execute(provider.Journal.Create);
        var done = connection.Query<AppliedMigration>(provider.Journal.SelectApplied).Select(a => a.Name).ToHashSet();

        foreach (var script in ScriptFiles.List(dialectDir).Where(s => !done.Contains(s.Name)))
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
