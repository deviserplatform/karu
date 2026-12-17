using System.Data;
using System.Data.Common;
using Dapper;
using Karu.Data.Platform;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "Guard against two platform histories on SQL Server" (design D13).</summary>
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

    /// <summary>The test login's default schema plus a platform schema <c>&lt;name&gt;_karu</c> that the login would own once it exists.</summary>
    private sealed class Fixture : IDisposable
    {
        public TestDb Db { get; } = new();
        public string Platform { get; }
        public SqlServerProvider Plain => Db.Provider;
        public SqlServerProvider Configured { get; }

        public Fixture()
        {
            Platform = Db.Name + "_karu";
            Configured = Db.NewProvider(Platform);
        }

        /// <summary>An existing install: platform tables, the application journal, one journal row and one audit row in the default schema.</summary>
        public void ExistingInstall()
        {
            new PlatformMigrationRunner(Plain.PlatformMigrations).Initialize();
            using var c = Db.Open();
            c.Execute(Plain.Journal.Create);
            c.Execute(Plain.Journal.Insert, new { name = "0001_create_product.sql", checksum = "abc", appliedAt = "2026-10-28T08:05:00Z" });
            c.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES (N'Catalogue.Product')");
            c.Execute("INSERT INTO karu_audit_entry(entity_type_id, record_key, action, actor_kind, model_commit, occurred_at) " +
                      "SELECT id, N'7', 'Created', 'System', N'abc', SYSDATETIMEOFFSET() FROM karu_entity_type");
        }

        public IReadOnlyList<string> Check(string? dataSource = "sql")
        {
            using var c = Db.Open();
            return Configured.CheckPlatformSchema(c, dataSource);
        }

        public int Count(string schema, string like = "karu[_]%")
        {
            using var c = Db.Open();
            return c.QuerySingle<int>("SELECT COUNT(*) FROM sys.tables WITH (NOLOCK) WHERE schema_id = SCHEMA_ID(@schema) AND name LIKE @like", new { schema, like });
        }

        public void Dispose() => Db.Dispose(); // drops every schema the login owns, among them the platform schema
    }

    [DbFact]
    public void Existing_install_opting_in_is_refused_with_the_steps_and_nothing_is_created_in_the_platform_schema()
    {
        using var f = new Fixture();
        f.ExistingInstall();

        var message = Assert.Single(f.Check());

        var current = f.Db.Name;
        var lines = message.Split('\n');
        Assert.Equal($"platform tables exist in schema '{current}', but data source 'sql' sets platformSchema '{f.Platform}'.", lines[0]);
        Assert.Equal("Move them before starting (one batch, with the runtime stopped):", lines[1]);
        Assert.Equal($"  IF SCHEMA_ID(N'{f.Platform}') IS NULL EXEC(N'CREATE SCHEMA \"{f.Platform}\"');", lines[2]);
        Assert.Equal("or remove platformSchema to keep them where they are.", lines[^1]);
        var alters = lines[3..^1];
        Assert.Contains($"  ALTER SCHEMA \"{f.Platform}\" TRANSFER \"{current}\".\"karu_user\";", alters);
        // The 16 platform tables, karu_migrations and karu_platform_migrations: all 18, in binary name order.
        Assert.Equal(PlatformNames.All.Count, alters.Length);
        Assert.Equal(PlatformNames.All.Order(StringComparer.Ordinal).Select(n => $"  ALTER SCHEMA \"{f.Platform}\" TRANSFER \"{current}\".\"{n}\";"), alters);

        // The check itself created nothing: the platform schema does not exist.
        using var c = f.Db.Open();
        Assert.Equal(0, c.QuerySingle<int>("SELECT COUNT(*) FROM sys.schemas WHERE name = @name", new { name = f.Platform }));

        // Without a data source name the message says default.
        Assert.Contains("but data source 'default' sets platformSchema", Assert.Single(f.Check(null)));
    }

    [DbFact]
    public void Applying_the_printed_steps_makes_the_guard_pass_and_keeps_the_history()
    {
        using var f = new Fixture();
        f.ExistingInstall();
        var steps = string.Join("\n", Assert.Single(f.Check()).Split('\n')[2..^1]);

        using (var c = f.Db.Open()) Exec(c, steps); // as printed, one batch

        Assert.Empty(f.Check());
        Assert.Equal(0, f.Count(f.Db.Name));
        Assert.Equal(PlatformNames.All.Count, f.Count(f.Platform));

        long Rows(string table)
        {
            using var c = f.Db.Open();
            return c.QuerySingle<long>($"SELECT COUNT(*) FROM \"{f.Platform}\".\"{table}\"");
        }
        var platformRows = Rows(PlatformNames.PlatformJournal);
        var journalRows = Rows(PlatformNames.Journal);
        Assert.Equal(1L, platformRows);
        Assert.Equal(1L, journalRows);

        // Starting now (platform initialization on the configured provider) re-applies nothing and reads the audit row.
        new PlatformMigrationRunner(f.Configured.PlatformMigrations).Initialize();
        Assert.Equal(platformRows, Rows(PlatformNames.PlatformJournal));
        Assert.Equal(journalRows, Rows(PlatformNames.Journal));
        using var read = f.Db.Open();
        Assert.Equal("7", read.QuerySingle<string>($"SELECT record_key FROM {f.Configured.PlatformNames.Quoted(PlatformTable.AuditEntry)}"));
        Assert.Equal("0001_create_product.sql", Assert.Single(read.Query<Karu.Data.Migrations.AppliedMigration>(f.Configured.Journal.SelectApplied)).Name);
    }

    [DbFact]
    public void Platform_tables_in_both_schemas_name_both_and_give_no_steps()
    {
        using var f = new Fixture();
        f.ExistingInstall();
        new PlatformMigrationRunner(f.Configured.PlatformMigrations).Initialize();

        var message = Assert.Single(f.Check());

        Assert.Contains($"schema '{f.Db.Name}'", message);
        Assert.Contains($"schema '{f.Platform}'", message);
        Assert.Contains("data source 'sql'", message);
        Assert.Contains("Merging the two histories is a manual decision; no steps are given.", message);
        Assert.DoesNotContain("ALTER SCHEMA", message);
        Assert.DoesNotContain("CREATE SCHEMA", message);
    }

    [DbFact]
    public void Another_schema_holding_platform_tables_is_ignored()
    {
        using var f = new Fixture();
        var other = f.Db.Name + "_other";
        new PlatformMigrationRunner(f.Db.NewProvider(other).PlatformMigrations).Initialize();
        Assert.Equal(17, f.Count(other));

        Assert.Empty(f.Check());
        Assert.Equal(0, f.Count(f.Db.Name));
        Assert.Equal(0, f.Count(f.Platform));
    }

    [DbFact]
    public void A_default_schema_without_platform_tables_passes_and_a_view_is_not_a_table()
    {
        using var f = new Fixture();
        Assert.Empty(f.Check());
        using (var c = f.Db.Open()) Exec(c, "CREATE VIEW karu_user AS SELECT 1 AS id");
        Assert.Empty(f.Check());
        using var read = f.Db.Open();
        Assert.Equal(0, read.QuerySingle<int>("SELECT COUNT(*) FROM sys.schemas WHERE name = @name", new { name = f.Platform }));
    }

    [DbFact]
    public void A_platform_schema_equal_to_the_default_schema_is_refused_because_application_tables_would_share_it()
    {
        using var f = new Fixture();
        var same = f.Db.NewProvider(f.Db.Name);
        using var c = f.Db.Open();
        Assert.Equal(
            $"platformSchema '{f.Db.Name}' of data source 'sql' would also hold the application's tables: it is the default schema of the connection's user.\n" +
            $"Choose another platformSchema, for example '{f.Db.Name}_platform', or give the user another default schema.",
            Assert.Single(same.CheckPlatformSchema(c, "sql")));
    }

    [Fact]
    public void A_provider_without_a_schema_never_opens_a_command_in_the_guard()
    {
        using var connection = new NoCommandConnection();
        Assert.Empty(SqlServerPlatformSchemaGuard.Check(connection, PlatformNames.Default));
        Assert.Empty(SqlServerPlatformSchemaGuard.Check(connection, PlatformNames.Default, "sql"));
    }

    [Fact]
    public void The_catalog_query_lists_every_platform_name_as_a_parameter()
    {
        var query = SqlServerPlatformSchemaGuard.CatalogQuery;
        Assert.Equal(18, PlatformNames.All.Count);
        Assert.Contains("IN (@n0, @n1, @n2, @n3, @n4, @n5, @n6, @n7, @n8, @n9, @n10, @n11, @n12, @n13, @n14, @n15, @n16, @n17)", query);
        Assert.DoesNotContain("@n18", query);
        Assert.Contains("t.schema_id = SCHEMA_ID()", query);
        Assert.EndsWith("ORDER BY t.name COLLATE Latin1_General_100_BIN2;", query);
    }
}
