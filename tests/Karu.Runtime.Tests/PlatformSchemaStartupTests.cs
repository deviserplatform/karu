using Dapper;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>add-platform-schema group 4 (design D5, spec "Guard against two platform histories"): runtime startup.</summary>
public sealed class PlatformSchemaStartupTests : IDisposable
{
    private const string Variable = "KARU_PS4_DATABASE";
    private readonly PgSchema _schema = new();
    private readonly string _root;
    private readonly string _platform;

    public PlatformSchemaStartupTests()
    {
        _platform = _schema.Name + "_karu";
        _root = TestSupport.CopyFixture("catalogue-refs", root => TestSupport.AddPostgresDataSource(root, Variable));
    }

    /// <summary>Applies the application scripts like `karu migrate`: the journal goes where the data source puts it.</summary>
    private void Migrate(string? platformSchema)
    {
        using var provider = new PostgreSqlProvider(_schema.ConnectionString, platformSchema);
        var result = new Karu.Data.Migrations.MigrationRunner(provider).Migrate(Path.Combine(_root, "migrations", PostgreSqlProvider.DialectName));
        Assert.True(result.Succeeded, result.Failure?.Message);
    }

    public void Dispose()
    {
        using (var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString))
        using (var c = admin.Connections.Open())
            c.Execute($"DROP SCHEMA IF EXISTS \"{_platform}\" CASCADE");
        _schema.Dispose();
        Directory.Delete(Path.GetDirectoryName(_root)!, true);
    }

    private void SetPlatformSchema(bool on)
    {
        var file = Path.Combine(_root, "infra", "datasources.yaml");
        var lines = File.ReadAllLines(file).Where(l => !l.StartsWith("postgres:", StringComparison.Ordinal)).ToList();
        lines.Add($"postgres: {{ dialect: postgresql, connectionEnv: {Variable}{(on ? $", platformSchema: {_platform}" : "")} }}");
        File.WriteAllLines(file, lines);
    }

    private WebApplication Build() => Build(_schema.ConnectionString);

    private WebApplication Build(string connectionString) => RuntimeHost.Build(new(_root, DataSource: "postgres"),
        TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
        name => name == Variable ? connectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);

    private RuntimeStartupException Refused()
    {
        var error = Assert.Throws<RuntimeStartupException>(Build);
        Assert.Equal(3, error.ExitCode);
        return error;
    }

    private long Scalar(string sql) => Scalar<long>(sql);

    private T Scalar<T>(string sql)
    {
        using var provider = new PostgreSqlProvider(_schema.ConnectionString);
        using var c = provider.Connections.Open();
        return c.QuerySingle<T>(sql);
    }

    private long Relations(string schema) => Scalar(
        $"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = '{schema}' AND c.relkind IN ('r','p') AND c.relname LIKE 'karu\\_%'");

    /// <summary>Starts once without a platform schema, so the current schema holds the platform tables, the journal and an audit row.</summary>
    private void ExistingInstall()
    {
        Migrate(null);
        using (Build()) { }
        using var provider = new PostgreSqlProvider(_schema.ConnectionString);
        using var c = provider.Connections.Open();
        c.Execute("INSERT INTO karu_audit_entry(entity_type_id, record_key, action, actor_kind, model_commit, occurred_at) " +
                  "SELECT id, '7', 'Created', 'System', 'abc', now() FROM karu_entity_type ORDER BY id LIMIT 1");
    }

    [PostgresFact]
    public void Existing_install_opting_in_exits_3_with_the_steps_and_creates_nothing_in_the_platform_schema()
    {
        ExistingInstall();
        SetPlatformSchema(true);

        var error = Refused();

        var message = error.Messages[0];
        // The journal is read from the (still empty) platform schema too, so the pending scripts are reported after the guard.
        Assert.All(error.Messages.Skip(1), m => Assert.StartsWith("Migration ", m));
        Assert.StartsWith($"platform tables exist in schema '{_schema.Name}', but data source 'postgres' sets platformSchema '{_platform}'.\n", message);
        Assert.Contains($"\n  CREATE SCHEMA IF NOT EXISTS \"{_platform}\";\n", message);
        Assert.Contains($"\n  ALTER TABLE \"{_schema.Name}\".\"karu_user\" SET SCHEMA \"{_platform}\";\n", message);
        Assert.EndsWith("\nor remove platformSchema to keep them where they are.", message);
        Assert.Equal(0L, Scalar($"SELECT count(*) FROM pg_namespace WHERE nspname = '{_platform}'"));
    }

    [PostgresFact]
    public void Applying_the_printed_steps_lets_it_start_and_keeps_earlier_audit_rows_without_rerunning_any_script()
    {
        ExistingInstall();
        var platformRows = Scalar("SELECT count(*) FROM karu_platform_migrations");
        var journalRows = Scalar("SELECT count(*) FROM karu_migrations");
        Assert.True(platformRows > 0 && journalRows > 0);
        SetPlatformSchema(true);
        var steps = string.Join("\n", Refused().Messages[0].Split('\n')[2..^1]);
        using (var provider = new PostgreSqlProvider(_schema.ConnectionString))
        using (var c = provider.Connections.Open())
            c.Execute(steps);

        using (Build()) { }

        Assert.Equal(0L, Relations(_schema.Name));
        Assert.Equal(PlatformNames.All.Count, (int)Relations(_platform));
        Assert.Equal(platformRows, Scalar($"SELECT count(*) FROM \"{_platform}\".\"{PlatformNames.PlatformJournal}\""));
        Assert.Equal(journalRows, Scalar($"SELECT count(*) FROM \"{_platform}\".\"{PlatformNames.Journal}\""));
        Assert.Equal("7", Scalar<string>($"SELECT record_key FROM \"{_platform}\".\"karu_audit_entry\""));
    }

    [PostgresFact]
    public void Platform_history_in_both_schemas_exits_3_naming_both_without_steps()
    {
        ExistingInstall();
        SetPlatformSchema(true);
        using (var configured = new PostgreSqlProvider(_schema.ConnectionString, _platform))
            new PlatformMigrationRunner(configured.PlatformMigrations).Initialize();

        var message = Refused().Messages[0];

        Assert.Contains($"schema '{_schema.Name}'", message);
        Assert.Contains($"schema '{_platform}'", message);
        Assert.DoesNotContain("ALTER TABLE", message);
    }

    [PostgresFact]
    public void A_platform_schema_named_like_the_role_with_user_first_in_the_search_path_exits_3_and_creates_nothing()
    {
        var role = Scalar<string>("SELECT current_user");
        var existedBefore = Scalar($"SELECT count(*) FROM pg_namespace WHERE nspname = '{role}'");
        var file = Path.Combine(_root, "infra", "datasources.yaml");
        var lines = File.ReadAllLines(file).Where(l => !l.StartsWith("postgres:", StringComparison.Ordinal)).ToList();
        lines.Add($"postgres: {{ dialect: postgresql, connectionEnv: {Variable}, platformSchema: {role} }}");
        File.WriteAllLines(file, lines);
        var builder = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = _schema.ConnectionString };
        builder["Search Path"] = $"\"$user\", {_schema.Name}";

        var error = Assert.Throws<RuntimeStartupException>(() => Build(builder.ConnectionString));

        Assert.Equal(3, error.ExitCode);
        Assert.StartsWith($"platformSchema '{role}' of data source 'postgres' would also hold the application's tables: " +
            $"the search_path is \"$user\", {_schema.Name}, and \"$user\" is the role '{role}'.\n", error.Messages[0]);
        Assert.Equal(existedBefore, Scalar($"SELECT count(*) FROM pg_namespace WHERE nspname = '{role}'"));
        Assert.Equal(0L, Relations(_schema.Name));
    }

    [PostgresFact]
    public void Another_schema_holding_platform_tables_does_not_stop_the_start()
    {
        using var other = new PgSchema();
        using (var provider = new PostgreSqlProvider(other.ConnectionString))
            new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
        SetPlatformSchema(true);
        Migrate(_platform);

        using (Build()) { }

        Assert.Equal(0L, Relations(_schema.Name));
        Assert.Equal(PlatformNames.All.Count, (int)Relations(_platform));
    }
}
