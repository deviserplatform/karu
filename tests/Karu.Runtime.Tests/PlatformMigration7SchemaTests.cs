using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Platform migration 7 at runtime startup (add-record-keys D12): a version 6 platform database upgrades when the runtime starts,
/// on SQLite and on PostgreSQL with a platform schema, and a broken platform reference exits 3 and leaves version 6.</summary>
public sealed class PlatformMigration7SchemaTests : IDisposable
{
    private const string Variable = "KARU_RK8_DATABASE";
    private const string At = "'2026-01-01 00:00:00.123'";
    private static readonly string Hash = new('a', 64);

    private PgSchema? _schema;
    private string? _root;
    private string? _platform;

    /// <summary>Scripts 1 to 6 only: a platform database at version 6.</summary>
    private sealed class Partial(IPlatformMigrationProvider inner, int upTo) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => inner.Scripts.Where(script => script.Version <= upTo).ToArray();
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
    }

    private static string[] Rows(string prefix) =>
    [
        $"INSERT INTO {prefix}karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:a','A',{At},{At})",
        $"INSERT INTO {prefix}karu_entity_type(qualified_name) VALUES('Catalogue.Product')",
        $"INSERT INTO {prefix}karu_audit_entry(entity_type_id,record_id,action,actor_kind,model_commit,occurred_at) VALUES(1,42,'Created','System','c1',{At})",
        $"INSERT INTO {prefix}karu_notification_definition(qualified_name) VALUES('Catalogue.Assigned')",
        $"INSERT INTO {prefix}karu_notification(definition_id,recipient_id,entity_type_id,record_id,message_key,message_text,created_at) VALUES(1,1,1,42,'k','text',{At})",
        $"INSERT INTO {prefix}karu_command_request(entity_type_id,record_id,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,42,'Catalogue.Publish','k1',1,'{Hash}',{At})",
    ];

    [Fact]
    public void Sqlite_start_upgrades_a_version_6_platform_database_and_keeps_every_row_with_key_42()
    {
        using var fixture = new PlatformRuntimeFixture(false);
        new PlatformMigrationRunner(new Partial(fixture.Provider.PlatformMigrations, 6)).Initialize();
        using (var db = fixture.Provider.Connections.Open())
        {
            foreach (var sql in Rows("")) db.Execute(sql);
            Assert.Equal(6, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        }

        using (fixture.Build()) { }

        using var after = fixture.Provider.Connections.Open();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], after.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        foreach (var table in new[] { "karu_audit_entry", "karu_notification", "karu_command_request" })
        {
            Assert.Equal("42", after.QuerySingle<string>($"SELECT record_key FROM {table}"));
            Assert.Equal("text", after.QuerySingle<string>($"SELECT typeof(record_key) FROM {table}"));
        }
        Assert.Equal(0, after.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE sql LIKE '%record_id%'"));
        Assert.Empty(after.Query("PRAGMA foreign_key_check"));
        Assert.Equal(1L, after.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void Sqlite_start_with_a_broken_platform_reference_exits_3_and_leaves_version_6_with_foreign_keys_on()
    {
        using var fixture = new PlatformRuntimeFixture(false);
        new PlatformMigrationRunner(new Partial(fixture.Provider.PlatformMigrations, 6)).Initialize();
        using (var db = fixture.Provider.Connections.Open())
        {
            foreach (var sql in Rows("")) db.Execute(sql);
            db.Execute("PRAGMA foreign_keys = OFF");
            db.Execute("INSERT INTO karu_user_role(user_id, role) VALUES(999, 'Sales')");
        }

        var error = Assert.Throws<RuntimeStartupException>(() => fixture.Build());

        Assert.Equal(3, error.ExitCode);
        Assert.Equal("Platform migration 0007_record_keys.sql left broken references in karu_user_role", Assert.Single(error.Messages));
        using var after = fixture.Provider.Connections.Open();
        Assert.Equal([1, 2, 3, 4, 5, 6], after.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(1, after.QuerySingle<int>("SELECT count(*) FROM pragma_table_info('karu_audit_entry') WHERE name='record_id'"));
        Assert.Equal("42", after.QuerySingle<string>("SELECT CAST(record_id AS TEXT) FROM karu_audit_entry"));
        Assert.Equal(1L, after.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [PostgresFact]
    public void Postgres_start_with_a_platform_schema_upgrades_the_platform_tables_and_leaves_the_business_tables()
    {
        _schema = new PgSchema();
        _platform = _schema.Name + "_karu";
        _root = TestSupport.CopyFixture("catalogue-refs", root => TestSupport.AddPostgresDataSource(root, Variable));
        var file = Path.Combine(_root, "infra", "datasources.yaml");
        File.WriteAllLines(file, File.ReadAllLines(file).Where(l => !l.StartsWith("postgres:", StringComparison.Ordinal))
            .Append($"postgres: {{ dialect: postgresql, connectionEnv: {Variable}, platformSchema: {_platform} }}"));
        using (var provider = new PostgreSqlProvider(_schema.ConnectionString, _platform))
        {
            var applied = new Karu.Data.Migrations.MigrationRunner(provider).Migrate(Path.Combine(_root, "migrations", PostgreSqlProvider.DialectName));
            Assert.True(applied.Succeeded, applied.Failure?.Message);
            new PlatformMigrationRunner(new Partial(provider.PlatformMigrations, 6)).Initialize();
            using var db = provider.Connections.Open();
            foreach (var sql in Rows($"\"{_platform}\".")) db.Execute(sql);
        }
        long BusinessTables() => Scalar<long>($"SELECT count(*) FROM information_schema.tables WHERE table_schema = '{_schema.Name}' AND table_name NOT LIKE 'karu\\_%'");
        var business = BusinessTables();
        Assert.True(business > 0);

        using (RuntimeHost.Build(new(_root, DataSource: "postgres"), TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
            name => name == Variable ? _schema.ConnectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null)) { }

        Assert.Equal(7L, Scalar<long>($"SELECT count(*) FROM \"{_platform}\".\"{PlatformNames.PlatformJournal}\""));
        Assert.Equal(7L, Scalar<long>($"SELECT max(version) FROM \"{_platform}\".\"{PlatformNames.PlatformJournal}\""));
        foreach (var table in new[] { "karu_audit_entry", "karu_notification", "karu_command_request" })
            Assert.Equal("42", Scalar<string>($"SELECT record_key FROM \"{_platform}\".\"{table}\""));
        Assert.Equal("text", Scalar<string>($"SELECT data_type FROM information_schema.columns WHERE table_schema = '{_platform}' AND table_name = 'karu_audit_entry' AND column_name = 'record_key'"));
        Assert.Equal(0L, Scalar<long>($"SELECT count(*) FROM information_schema.tables WHERE table_schema = '{_schema.Name}' AND table_name LIKE 'karu\\_platform%'"));
        Assert.Equal(business, BusinessTables());
    }

    private T Scalar<T>(string sql)
    {
        using var provider = new PostgreSqlProvider(_schema!.ConnectionString);
        using var c = provider.Connections.Open();
        return c.QuerySingle<T>(sql);
    }

    public void Dispose()
    {
        if (_schema is null) return;
        using (var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString))
        using (var c = admin.Connections.Open())
            c.Execute($"DROP SCHEMA IF EXISTS \"{_platform}\" CASCADE");
        _schema.Dispose();
        if (_root is not null) Directory.Delete(Path.GetDirectoryName(_root)!, true);
    }
}
