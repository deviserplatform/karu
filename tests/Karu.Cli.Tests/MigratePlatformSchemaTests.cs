using Dapper;
using Karu.Cli;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;

namespace Karu.Cli.Tests;

/// <summary>add-platform-schema group 4 (design D5): <c>karu migrate</c> refuses a second platform history and exits 1.</summary>
[Collection(CliCollection.Name)]
public sealed class MigratePlatformSchemaTests : IDisposable
{
    private const string Variable = "KARU_PS4_CLI_DATABASE";
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-ps4-" + Guid.NewGuid().ToString("N"));
    private readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    private readonly PgSchema? _schema = PgSchema.ServerConnectionString is null ? null : new PgSchema();
    private string Model => Path.Combine(_tmp, "model");
    private string Platform => _schema!.Name + "_karu";

    public MigratePlatformSchemaTests()
    {
        if (_schema is null) return;
        CopyDir(PilotPath(), Model);
        SampleApprovals.RemoveScenarios(Model);
        File.Delete(Path.Combine(Model, "features", "catalogue", "BrandSummary.sqlserver.sql")); // the copy declares no SQL Server (KARU604)
        foreach (var d in new[] { "data" })
            if (Directory.Exists(Path.Combine(Model, d))) Directory.Delete(Path.Combine(Model, d), true);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
        Environment.SetEnvironmentVariable(Variable, _schema.ConnectionString);
        SetPlatformSchema(false);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        Environment.SetEnvironmentVariable(Variable, null);
        if (_schema is not null)
        {
            using (var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString))
            using (var c = admin.Connections.Open())
                c.Execute($"DROP SCHEMA IF EXISTS \"{Platform}\" CASCADE");
            _schema.Dispose();
        }
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    static string PilotPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "backoffice");
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private void SetPlatformSchema(bool on) =>
        File.WriteAllText(Path.Combine(Model, "infra", "datasources.yaml"),
            $"default: {{ dialect: sqlite, file: data/backoffice.db }}\npostgres: {{ dialect: postgresql, connectionEnv: {Variable}{(on ? $", platformSchema: {Platform}" : "")} }}\n");

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    private long Scalar(string sql)
    {
        using var provider = new PostgreSqlProvider(_schema!.ConnectionString);
        using var c = provider.Connections.Open();
        return c.QuerySingle<long>(sql);
    }

    [PostgresFact]
    public void Migrate_refuses_an_existing_install_that_opts_in_and_writes_nothing()
    {
        Assert.Equal(0, Run("migrate", Model, "--datasource", "postgres").Code);
        using (var plain = new PostgreSqlProvider(_schema!.ConnectionString))
            new PlatformMigrationRunner(plain.PlatformMigrations).Initialize();
        var journalRows = Scalar("SELECT count(*) FROM karu_migrations");
        Assert.True(journalRows > 0);
        SetPlatformSchema(true);

        var r = Run("migrate", Model, "--datasource", "postgres");

        Assert.Equal(1, r.Code);
        Assert.Empty(r.Out);
        Assert.StartsWith($"platform tables exist in schema '{_schema.Name}', but data source 'postgres' sets platformSchema '{Platform}'.\n" +
            "Move them before starting (one transaction, with the runtime stopped):\n" +
            $"  CREATE SCHEMA IF NOT EXISTS \"{Platform}\";\n", r.Err);
        Assert.Contains($"  ALTER TABLE \"{_schema.Name}\".\"karu_user\" SET SCHEMA \"{Platform}\";\n", r.Err);
        Assert.Contains("or remove platformSchema to keep them where they are.", r.Err);
        Assert.Equal(0L, Scalar($"SELECT count(*) FROM pg_namespace WHERE nspname = '{Platform}'")); // no karu_migrations created there
        Assert.Equal(journalRows, Scalar("SELECT count(*) FROM karu_migrations"));
    }

    [PostgresFact]
    public void Migrate_refuses_a_search_path_that_would_put_application_tables_into_the_platform_schema()
    {
        SetPlatformSchema(true);
        var builder = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = _schema!.ConnectionString };
        builder["Search Path"] = $"\"{Platform}\", {_schema.Name}";
        Environment.SetEnvironmentVariable(Variable, builder.ConnectionString);

        var r = Run("migrate", Model, "--datasource", "postgres");

        Assert.Equal(1, r.Code);
        Assert.Empty(r.Out);
        Assert.StartsWith($"platformSchema '{Platform}' of data source 'postgres' would also hold the application's tables: " +
            $"the search_path is \"{Platform}\", {_schema.Name}.\n", r.Err);
        Assert.Equal(0L, Scalar($"SELECT count(*) FROM pg_namespace WHERE nspname = '{Platform}'"));
        Assert.Equal(0L, Scalar($"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = '{_schema.Name}'"));
    }

    [PostgresFact]
    public void Migrate_with_a_platform_schema_and_a_clean_current_schema_puts_the_journal_in_the_platform_schema()
    {
        SetPlatformSchema(true);

        var r = Run("migrate", Model, "--datasource", "postgres");

        Assert.Equal(0, r.Code);
        Assert.True(Scalar($"SELECT count(*) FROM \"{Platform}\".\"{PlatformNames.Journal}\"") > 0);
        Assert.Equal(0L, Scalar($"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = '{_schema!.Name}' AND c.relname = '{PlatformNames.Journal}'"));
    }
}
