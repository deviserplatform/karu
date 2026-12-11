using Dapper;
using Karu.Data.Platform;
using Xunit;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Design D12: PostgreSQL has no session hook, so startup behaves as before.</summary>
public sealed class PlatformMigrationSessionTests
{
    private static string Sha(string sql) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sql)));

    private static void AssertJournal(PostgreSqlProvider provider, string journal)
    {
        Assert.Null(provider.PlatformMigrations.Session);
        var scripts = provider.PlatformMigrations.Scripts.OrderBy(s => s.Version).ToArray();
        var expected = scripts.Select(s => (s.Version, s.Name, Checksum: Sha(s.Sql))).ToArray();
        for (var run = 0; run < 2; run++)
        {
            new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
            using var c = provider.Connections.Open();
            var rows = c.Query($"SELECT version, name, checksum FROM {journal} ORDER BY version")
                .Select(r => ((int)r.version, (string)r.name, (string)r.checksum)).ToArray();
            Assert.Equal(expected, rows);
        }
    }

    [PostgresFact]
    public void Startup_without_the_hook_keeps_the_journal_and_checksums()
    {
        using var schema = new PgSchema();
        AssertJournal(schema.Provider, PlatformNames.PlatformJournal);
    }

    [PostgresFact]
    public void Startup_without_the_hook_keeps_the_journal_and_checksums_with_a_platform_schema()
    {
        using var schema = new PgSchema();
        var platform = schema.Name + "_karu";
        using var provider = new PostgreSqlProvider(schema.ConnectionString, platform);
        try { AssertJournal(provider, $"\"{platform}\".\"{PlatformNames.PlatformJournal}\""); }
        finally
        {
            using var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString);
            using var c = admin.Connections.Open();
            Exec(c, $"DROP SCHEMA IF EXISTS \"{platform}\" CASCADE");
        }
    }
}
