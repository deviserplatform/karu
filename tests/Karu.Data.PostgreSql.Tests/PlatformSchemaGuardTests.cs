using System.Data;
using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Sqlite;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-platform-schema group 4 (design D5): the startup guard against a second platform history.</summary>
public sealed class PlatformSchemaGuardTests
{
    /// <summary>A connection that fails the test when anything asks it for a command or a transaction.</summary>
    private sealed class NoCommandConnection : DbConnection
    {
        [System.Diagnostics.CodeAnalysis.AllowNull] public override string ConnectionString { get; set; } = "";
        public override string Database => "";
        public override string DataSource => "";
        public override string ServerVersion => "";
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) => throw new InvalidOperationException("used");
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new InvalidOperationException("transaction opened");
        protected override DbCommand CreateDbCommand() => throw new InvalidOperationException("command opened");
    }

    /// <summary>The test schema plus a platform schema name that is dropped on dispose.</summary>
    private sealed class Fixture : IDisposable
    {
        public PgSchema Schema { get; } = new();
        public string Platform { get; }
        public PostgreSqlProvider Plain => Schema.Provider;
        public PostgreSqlProvider Configured { get; }

        public Fixture()
        {
            Platform = Schema.Name + "_karu";
            Configured = new PostgreSqlProvider(Schema.ConnectionString, Platform);
        }

        /// <summary>An existing install: platform tables, the application journal, one journal row and one audit row in the test schema.</summary>
        public void ExistingInstall()
        {
            new PlatformMigrationRunner(Plain.PlatformMigrations).Initialize();
            using var c = Schema.Open();
            c.Execute(Plain.Journal.Create);
            c.Execute(Plain.Journal.Insert, new { name = "0001_create_product.sql", checksum = "abc", appliedAt = "2026-10-28T08:05:00Z" });
            c.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES ('Catalogue.Product')");
            c.Execute("INSERT INTO karu_audit_entry(entity_type_id, record_key, action, actor_kind, model_commit, occurred_at) " +
                      "SELECT id, '7', 'Created', 'System', 'abc', now() FROM karu_entity_type");
        }

        public IReadOnlyList<string> Check(string? dataSource = "postgres")
        {
            using var c = Schema.Open();
            return Configured.CheckPlatformSchema(c, dataSource);
        }

        public long Count(string schema, string like = "karu\\_%")
        {
            using var c = Schema.Open();
            return c.QuerySingle<long>("SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
                "WHERE n.nspname = @schema AND c.relkind IN ('r','p') AND c.relname LIKE @like", new { schema, like });
        }

        public void Dispose()
        {
            Configured.Dispose();
            using var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString);
            using var c = admin.Connections.Open();
            Exec(c, $"DROP SCHEMA IF EXISTS \"{Platform}\" CASCADE");
            Schema.Dispose();
        }
    }

    [PostgresFact]
    public void Existing_install_opting_in_is_refused_with_the_steps_and_nothing_is_created_in_the_platform_schema()
    {
        using var f = new Fixture();
        f.ExistingInstall();

        var message = Assert.Single(f.Check());

        var current = f.Schema.Name;
        var lines = message.Split('\n');
        Assert.Equal($"platform tables exist in schema '{current}', but data source 'postgres' sets platformSchema '{f.Platform}'.", lines[0]);
        Assert.Equal("Move them before starting (one transaction, with the runtime stopped):", lines[1]);
        Assert.Equal($"  CREATE SCHEMA IF NOT EXISTS \"{f.Platform}\";", lines[2]);
        Assert.Equal("or remove platformSchema to keep them where they are.", lines[^1]);
        var alters = lines[3..^1];
        Assert.All(alters, l => Assert.Matches($"^  ALTER TABLE \"{current}\"\\.\"karu_[a-z_]+\" SET SCHEMA \"{f.Platform}\";$", l));
        Assert.Contains($"  ALTER TABLE \"{current}\".\"karu_user\" SET SCHEMA \"{f.Platform}\";", alters);
        // The 16 platform tables, karu_migrations and karu_platform_migrations: all 18, in relname order.
        Assert.Equal(PlatformNames.All.Count, alters.Length);
        Assert.Equal(PlatformNames.All.Order(StringComparer.Ordinal).Select(n => $"  ALTER TABLE \"{current}\".\"{n}\" SET SCHEMA \"{f.Platform}\";"), alters);

        // The check itself created nothing: the platform schema does not exist.
        using var c = f.Schema.Open();
        Assert.Equal(0L, c.QuerySingle<long>("SELECT count(*) FROM pg_namespace WHERE nspname = @name", new { name = f.Platform }));
    }

    [PostgresFact]
    public void The_data_source_name_defaults_to_default_in_the_message()
    {
        using var f = new Fixture();
        f.ExistingInstall();
        Assert.Contains("but data source 'default' sets platformSchema", Assert.Single(f.Check(null)));
    }

    [PostgresFact]
    public void Applying_the_printed_steps_makes_the_guard_pass_and_keeps_the_history()
    {
        using var f = new Fixture();
        f.ExistingInstall();
        var steps = string.Join("\n", Assert.Single(f.Check()).Split('\n')[2..^1]);

        using (var c = f.Schema.Open()) Exec(c, steps); // as printed, one command

        Assert.Empty(f.Check());
        Assert.Equal(0L, f.Count(f.Schema.Name));
        Assert.Equal((long)PlatformNames.All.Count, f.Count(f.Platform));

        long Rows(string table)
        {
            using var c = f.Schema.Open();
            return c.QuerySingle<long>($"SELECT count(*) FROM \"{f.Platform}\".\"{table}\"");
        }
        var platformRows = Rows(PlatformNames.PlatformJournal);
        var journalRows = Rows(PlatformNames.Journal);
        Assert.True(platformRows > 0);
        Assert.Equal(1L, journalRows);

        // Starting now (platform initialization on the configured provider) re-applies nothing and reads the audit row.
        new PlatformMigrationRunner(f.Configured.PlatformMigrations).Initialize();
        Assert.Equal(platformRows, Rows(PlatformNames.PlatformJournal));
        Assert.Equal(journalRows, Rows(PlatformNames.Journal));
        using var read = f.Schema.Open();
        Assert.Equal("7", read.QuerySingle<string>($"SELECT record_key FROM {f.Configured.PlatformNames.Quoted(PlatformTable.AuditEntry)}"));
        Assert.Equal("0001_create_product.sql", read.QuerySingle<string>(f.Configured.Journal.SelectApplied));
    }

    [PostgresFact]
    public void Platform_tables_in_both_schemas_name_both_and_give_no_steps()
    {
        using var f = new Fixture();
        f.ExistingInstall();
        new PlatformMigrationRunner(f.Configured.PlatformMigrations).Initialize();

        var message = Assert.Single(f.Check());

        Assert.Contains($"schema '{f.Schema.Name}'", message);
        Assert.Contains($"schema '{f.Platform}'", message);
        Assert.Contains("data source 'postgres'", message);
        Assert.DoesNotContain("ALTER TABLE", message);
        Assert.DoesNotContain("CREATE SCHEMA", message);
    }

    [PostgresFact]
    public void Another_schema_holding_platform_tables_is_ignored()
    {
        using var f = new Fixture();
        using var other = new PgSchema();
        new PlatformMigrationRunner(other.Provider.PlatformMigrations).Initialize();
        Assert.Equal((long)PlatformNames.All.Count - 1, f.Count(other.Name)); // all but karu_migrations

        Assert.Empty(f.Check());
    }

    [PostgresFact]
    public void A_current_schema_without_platform_tables_passes_and_a_view_is_not_a_table()
    {
        using var f = new Fixture();
        using (var c = f.Schema.Open()) Exec(c, "CREATE VIEW karu_user AS SELECT 1 AS id");
        Assert.Empty(f.Check());
    }

    [PostgresFact]
    public void A_platform_schema_equal_to_the_current_schema_is_refused_because_application_tables_would_share_it()
    {
        using var f = new Fixture();
        f.ExistingInstall();
        using var same = new PostgreSqlProvider(f.Schema.ConnectionString, f.Schema.Name);
        using var c = f.Schema.Open();
        Assert.Equal(
            $"platformSchema '{f.Schema.Name}' of data source 'postgres' would also hold the application's tables: the search_path is {f.Schema.Name}.\n" +
            $"Choose another platformSchema, for example '{f.Schema.Name}_platform', or give the role a search_path that does not resolve to '{f.Schema.Name}'.",
            Assert.Single(same.CheckPlatformSchema(c, "postgres")));
    }

    /// <summary>Opens a connection to the test schema's database with its own search_path; the caller disposes both.</summary>
    private static (PostgreSqlProvider Provider, DbConnection Connection) OpenWithSearchPath(PgSchema schema, string searchPath, string? platform)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = schema.ConnectionString };
        builder["Search Path"] = searchPath;
        var provider = new PostgreSqlProvider(builder.ConnectionString, platform);
        return (provider, provider.Connections.Open());
    }

    private static string RoleName(PgSchema schema)
    {
        using var c = schema.Open();
        return c.QuerySingle<string>("SELECT current_user");
    }

    [PostgresFact]
    public void A_platform_schema_named_like_the_role_is_refused_when_the_search_path_starts_with_user_and_nothing_is_created()
    {
        using var schema = new PgSchema();
        var role = RoleName(schema);
        using var probe = schema.Open();
        var existedBefore = probe.QuerySingle<long>("SELECT count(*) FROM pg_namespace WHERE nspname = @role", new { role });

        var (provider, c) = OpenWithSearchPath(schema, $"\"$user\", {schema.Name}", role);
        using (provider)
        using (c)
        {
            Assert.Equal($"\"$user\", {schema.Name}", c.QuerySingle<string>("SHOW search_path"));
            var message = Assert.Single(provider.CheckPlatformSchema(c, "postgres"));
            var example = role.Length + 9 <= 63 ? $", for example '{role}_platform'" : "";
            Assert.Equal(
                $"platformSchema '{role}' of data source 'postgres' would also hold the application's tables: " +
                $"the search_path is \"$user\", {schema.Name}, and \"$user\" is the role '{role}'.\n" +
                $"Choose another platformSchema{example}, or give the role a search_path that does not resolve to '{role}'.",
                message);
        }
        Assert.Equal(existedBefore, probe.QuerySingle<long>("SELECT count(*) FROM pg_namespace WHERE nspname = @role", new { role }));
    }

    [PostgresFact]
    public void A_search_path_naming_the_not_yet_created_platform_schema_first_is_refused()
    {
        using var f = new Fixture();
        var (provider, c) = OpenWithSearchPath(f.Schema, $"\"{f.Platform}\", {f.Schema.Name}", f.Platform);
        using (provider)
        using (c)
        {
            Assert.Equal(f.Schema.Name, c.QuerySingle<string>("SELECT current_schema()")); // the platform schema does not exist yet
            Assert.StartsWith($"platformSchema '{f.Platform}' of data source 'postgres' would also hold the application's tables: the search_path is ",
                Assert.Single(provider.CheckPlatformSchema(c, "postgres")));
        }
    }

    [PostgresFact]
    public void A_role_named_like_the_platform_schema_passes_when_an_existing_schema_comes_first_in_the_search_path()
    {
        using var schema = new PgSchema();
        var role = RoleName(schema);
        var (provider, c) = OpenWithSearchPath(schema, $"{schema.Name}, \"$user\"", role);
        using (provider)
        using (c)
            Assert.Empty(provider.CheckPlatformSchema(c, "postgres"));
    }

    [Theory]
    [InlineData("\"$user\", public", "$user|public")]
    [InlineData("$user,public", "$user|public")]
    [InlineData("t_abc", "t_abc")]
    [InlineData("Karu, \"Mixed\"\"Q\"", "karu|Mixed\"Q")]
    [InlineData("", "")]
    public void Search_path_entries_are_split_unquoted_and_folded(string setting, string expected)
    {
        Assert.Equal(expected, string.Join("|", PlatformSchemaGuard.SearchPathEntries(setting)));
    }

    [Fact]
    public void A_postgresql_provider_without_a_schema_never_opens_a_command()
    {
        using var provider = new PostgreSqlProvider(null);
        using var connection = new NoCommandConnection();
        Assert.Empty(provider.CheckPlatformSchema(connection, "postgres"));
        Assert.Empty(PlatformSchemaGuard.Check(connection, PlatformNames.Default));
    }

    [Fact]
    public void A_sqlite_provider_never_opens_a_command()
    {
        var provider = new SqliteProvider(":memory:");
        using var connection = new NoCommandConnection();
        Assert.Empty(((IDialectProvider)provider).CheckPlatformSchema(connection, "default"));
    }
}
