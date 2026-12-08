using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using Karu.Data.Query;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-platform-schema group 3: the PostgreSQL provider with a platform schema (design D3, D4).</summary>
public sealed class PlatformSchemaTests
{
    private const string TableCount =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = '{0}' AND table_name LIKE 'karu\\_%'";

    /// <summary>A provider whose platform names live in <c>&lt;PgSchema.Name&gt;_karu</c>; the schema is dropped on dispose.</summary>
    private sealed class Platform : IDisposable
    {
        private readonly PgSchema _schema;
        public Platform(PgSchema schema)
        {
            _schema = schema;
            Name = schema.Name + "_karu";
            Provider = new PostgreSqlProvider(schema.ConnectionString, Name);
        }
        public string Name { get; }
        public PostgreSqlProvider Provider { get; }
        public void Dispose()
        {
            Provider.Dispose();
            using var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString);
            using var c = admin.Connections.Open();
            Exec(c, $"DROP SCHEMA IF EXISTS \"{Name}\" CASCADE");
        }
    }

    private static long Count(PostgreSqlProvider provider, string schemaName)
    {
        using var c = provider.Connections.Open();
        return c.QuerySingle<long>(string.Format(TableCount, schemaName));
    }

    private static Dictionary<int, string> Checksums(PostgreSqlProvider provider, string schemaName)
    {
        using var c = provider.Connections.Open();
        return c.Query($"SELECT version, checksum FROM \"{schemaName}\".\"{PlatformNames.PlatformJournal}\"")
            .ToDictionary(r => (int)r.version, r => (string)r.checksum);
    }

    [PostgresFact]
    public void Fresh_and_repeated_startup_creates_the_platform_tables_and_journal_in_the_platform_schema()
    {
        using var schema = new PgSchema();
        using var platform = new Platform(schema);
        using var plain = new PgSchema();

        new PlatformMigrationRunner(platform.Provider.PlatformMigrations).Initialize();
        new PlatformMigrationRunner(platform.Provider.PlatformMigrations).Initialize();
        new PlatformMigrationRunner(plain.Provider.PlatformMigrations).Initialize();

        // 16 platform tables plus karu_platform_migrations.
        Assert.Equal(17, Count(platform.Provider, platform.Name));
        Assert.Equal(0, Count(platform.Provider, schema.Name));
        using (var c = platform.Provider.Connections.Open())
            Assert.Equal(6L, c.QuerySingle<long>($"SELECT count(*) FROM \"{platform.Name}\".\"{PlatformNames.PlatformJournal}\""));
        Assert.Equal(Checksums(plain.Provider, plain.Name), Checksums(platform.Provider, platform.Name));
        Assert.Equal(6, Checksums(platform.Provider, platform.Name).Count);
    }

    [PostgresFact]
    public void Search_path_does_not_leak_after_initialization_commits()
    {
        using var schema = new PgSchema();
        using var platform = new Platform(schema);
        new PlatformMigrationRunner(platform.Provider.PlatformMigrations).Initialize();
        using var c = platform.Provider.Connections.Open();
        Assert.Equal(schema.Name, Scalar(c, "SELECT current_schema()"));
        Assert.Equal(schema.Name, Scalar(c, "SELECT current_schema()"));
    }

    [PostgresFact]
    public void Migrate_creates_the_application_journal_in_the_platform_schema_and_status_reads_a_missing_schema_as_nothing_applied()
    {
        using var schema = new PgSchema();
        using var platform = new Platform(schema);
        var dir = Path.Combine(Path.GetTempPath(), "karu-ps3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "0001_create_t.sql"), "CREATE TABLE t (id integer);\n");
            var snapshot = Path.Combine(dir, "model-snapshot.json");

            var before = MigrationStatus.Check(platform.Provider, null, dir, snapshot, ModelSnapshot.Empty);
            var pending = Assert.Single(before);
            Assert.Equal(MigrationProblemKind.PendingScript, pending.Kind);

            var result = new MigrationRunner(platform.Provider).Migrate(dir);
            Assert.True(result.Succeeded, result.Failure?.Message);
            Assert.Equal(["0001_create_t.sql"], result.Applied);

            using (var c = platform.Provider.Connections.Open())
            {
                Assert.Equal(1L, c.QuerySingle<long>($"SELECT count(*) FROM \"{platform.Name}\".\"{PlatformNames.Journal}\""));
                Assert.Equal(0L, c.QuerySingle<long>(
                    $"SELECT count(*) FROM information_schema.tables WHERE table_schema = '{schema.Name}' AND table_name = '{PlatformNames.Journal}'"));
            }
            Assert.Empty(MigrationStatus.Check(platform.Provider, null, dir, snapshot, ModelSnapshot.Empty));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Pending_approval_query_is_qualified_with_the_platform_schema_golden()
    {
        using var provider = new PostgreSqlProvider(null, "karu");
        var compiler = provider.QueryCompiler;
        var pending = new ApprovalPendingQuery(7, ["Approver"], [MappedReadModelG5.Product, MappedReadModelG5.Order, MappedReadModelG5.Category, MappedReadModelG5.Item], 1, 20);
        var actual = $"-- data\n{compiler.Compile(pending).Sql}\n\n-- count\n{compiler.Compile(pending with { Count = true }).Sql}\n";
        AssertGolden("approval_pending_platform_schema.postgresql.sql", actual);
    }

    [Fact]
    public void Journal_and_platform_statements_are_qualified_and_create_the_schema()
    {
        using var provider = new PostgreSqlProvider(null, "karu");
        Assert.StartsWith("CREATE SCHEMA IF NOT EXISTS \"karu\";\nCREATE TABLE IF NOT EXISTS \"karu\".\"karu_migrations\"", provider.Journal.Create);
        Assert.Contains("\"karu\".\"karu_migrations\"", provider.Journal.SelectApplied);
        Assert.Contains("\"karu\".\"karu_migrations\"", provider.Journal.Insert);
        Assert.Contains("\"karu\".\"karu_platform_migrations\"", provider.PlatformMigrations.CreateJournal);
        Assert.Contains("\"karu\".\"karu_platform_migrations\"", provider.PlatformMigrations.ReadJournal);
        Assert.Contains("\"karu\".\"karu_platform_migrations\"", provider.PlatformMigrations.InsertJournal);
        Assert.Equal("karu", provider.PlatformNames.Schema);
        Assert.Same(PlatformNames.Default, new PostgreSqlProvider(null).PlatformNames);
    }
}
