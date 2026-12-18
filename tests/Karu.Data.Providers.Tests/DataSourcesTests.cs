using Karu.Data.PostgreSql;
using Karu.Metamodel;
using Karu.Data.SqlServer;
using Karu.Data.Sqlite;
using static Karu.Data.Providers.Tests.TestSupport;

namespace Karu.Data.Providers.Tests;

public class DataSourcesTests
{
    private const string Connection = "Host=127.0.0.1;Port=1;Username=karu;Password=s3cret;Database=karu";
    private static readonly string ModelRoot = Path.Combine(Path.GetTempPath(), "karu-model-root");

    [Fact]
    public void Known_lists_the_providers_limits()
    {
        Assert.Equal([new Karu.Model.DialectLimits("sqlite", 15), new Karu.Model.DialectLimits("postgresql", 28),
            new Karu.Model.DialectLimits("sqlserver", 28, 1700, 900)], DataSources.Known);
        Assert.Equal(Karu.Model.DialectLimits.Known, DataSources.Known);
    }

    [Fact]
    public void Default_is_selected_when_no_name_is_given()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), PostgresDef()), ModelRoot, null, null, Env());
        using var active = s.Active;
        Assert.Null(s.Error);
        Assert.Equal("default", active!.Name);
        Assert.IsType<SqliteProvider>(active.Provider);
        Assert.Equal("sqlite", active.Dialect);
    }

    [Fact]
    public void Karu_datasource_variable_selects_and_explicit_name_wins()
    {
        var model = AppWith(SqliteDef(), SqliteDef("other", "data/other.db"), PostgresDef());
        var env = Env(("KARU_DATASOURCE", "other"), ("KARU_POSTGRES_CONNECTION", Connection));

        using (var fromEnv = DataSources.Select(model, ModelRoot, null, null, env).Active)
            Assert.Equal("other", fromEnv!.Name);

        var explicitName = DataSources.Select(model, ModelRoot, "postgres", null, env);
        using var active = explicitName.Active;
        Assert.Equal("postgres", active!.Name);
        Assert.IsType<PostgreSqlProvider>(active.Provider);
        Assert.Null(active.DatabaseFile);
        Assert.Equal(Path.Combine(ModelRoot, "migrations", "postgresql"), active.DialectDir(ModelRoot));
    }

    [Fact]
    public void Selection_passes_the_platform_schema_to_the_postgresql_provider()
    {
        var env = Env(("KARU_POSTGRES_CONNECTION", Connection));
        var def = PostgresDef() with { PlatformSchema = "karu" };
        using (var withSchema = DataSources.Select(AppWith(SqliteDef(), def), ModelRoot, "postgres", null, env).Active)
            Assert.Equal("karu", ((PostgreSqlProvider)withSchema!.Provider).PlatformNames.Schema);
        using (var without = DataSources.Select(AppWith(SqliteDef(), PostgresDef()), ModelRoot, "postgres", null, env).Active)
            Assert.Null(((PostgreSqlProvider)without!.Provider).PlatformNames.Schema);
    }

    [Fact]
    public void Blank_variable_falls_back_to_default()
    {
        using var active = DataSources.Select(AppWith(SqliteDef()), ModelRoot, "", null, Env(("KARU_DATASOURCE", " "))).Active;
        Assert.Equal("default", active!.Name);
    }

    [Fact]
    public void Unknown_name_lists_the_declared_names()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), PostgresDef()), ModelRoot, "staging", null, Env());
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.UnknownName, s.Error!.Kind);
        Assert.False(s.Error.IsUsageError);
        Assert.Equal("data source 'staging' is not declared; declared data sources: default, postgres", s.Error.Message);
    }

    [Fact]
    public void Unset_connection_variable_is_named()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), PostgresDef()), ModelRoot, "postgres", null, Env());
        Assert.Equal(DataSourceErrorKind.ConnectionVariableUnset, s.Error!.Kind);
        Assert.False(s.Error.IsUsageError);
        Assert.Equal("environment variable KARU_POSTGRES_CONNECTION for data source 'postgres' is not set", s.Error.Message);
    }

    [Fact]
    public void Invalid_connection_string_is_reported_without_its_value()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), PostgresDef()), ModelRoot, "postgres", null,
            Env(("KARU_POSTGRES_CONNECTION", "Hostx=db;Password=s3cret")));
        Assert.Equal(DataSourceErrorKind.InvalidConnectionString, s.Error!.Kind);
        Assert.DoesNotContain("s3cret", s.Error.Message);
        Assert.Contains("KARU_POSTGRES_CONNECTION", s.Error.Message);
    }

    [Fact]
    public void Database_option_is_refused_for_postgresql()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), PostgresDef()), ModelRoot, "postgres", "x.db", Env(("KARU_POSTGRES_CONNECTION", Connection)));
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.DatabaseOptionNotSqlite, s.Error!.Kind);
        Assert.True(s.Error.IsUsageError);
        Assert.Equal("--database applies only to sqlite data sources; data source 'postgres' is postgresql", s.Error.Message);
        Assert.DoesNotContain("s3cret", s.Error.Message);
    }

    [Fact]
    public void Sqlite_file_is_resolved_against_the_model_root_and_the_override_against_the_current_directory()
    {
        using (var declared = DataSources.Select(AppWith(SqliteDef()), ModelRoot, null, null, Env()).Active)
            Assert.Equal(Path.Combine(ModelRoot, "data", "backoffice.db"), declared!.DatabaseFile);
        using (var fallback = DataSources.Select(AppWith(SqliteDef(file: null)), ModelRoot, null, null, Env()).Active)
            Assert.Equal(Path.Combine(ModelRoot, "data", "app.db"), fallback!.DatabaseFile);
        using var overridden = DataSources.Select(AppWith(SqliteDef()), ModelRoot, null, "x.db", Env()).Active;
        Assert.Equal(Path.GetFullPath("x.db"), overridden!.DatabaseFile);
    }

    [Fact]
    public void Probe_renders_without_a_connection()
    {
        Assert.IsType<SqliteProvider>(DataSources.Probe("sqlite"));
        var pg = DataSources.Probe("postgresql");
        Assert.Equal("postgresql", pg.Name);
        Assert.Equal("no connection string", Assert.Throws<InvalidOperationException>(() => pg.Connections.Open()).Message);
        Assert.Contains("sqlite, postgresql, sqlserver", Assert.Throws<ArgumentException>(() => DataSources.Probe("oracle")).Message);
    }

    [Fact]
    public void Probe_renders_sqlserver_without_a_connection()
    {
        var mssql = DataSources.Probe("sqlserver");
        Assert.IsType<SqlServerProvider>(mssql);
        Assert.Equal("sqlserver", mssql.Name);
        Assert.Throws<InvalidOperationException>(() => mssql.Connections.Open());
    }

    private const string MssqlConnection = "Server=127.0.0.1,1;User ID=karu;Password=***;Database=karu;TrustServerCertificate=true";

    [Fact]
    public void Sqlserver_source_is_selected_by_name_with_its_connection_and_platform_schema()
    {
        var env = Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection));
        var def = SqlServerDef() with { PlatformSchema = "karu" };
        var s = DataSources.Select(AppWith(SqliteDef(), def), ModelRoot, "sqlserver", null, env);
        using var active = s.Active;
        Assert.Null(s.Error);
        Assert.Equal("sqlserver", active!.Name);
        Assert.Equal("sqlserver", active.Dialect);
        Assert.IsType<SqlServerProvider>(active.Provider);
        Assert.Null(active.DatabaseFile);
        Assert.Equal(Path.Combine(ModelRoot, "migrations", "sqlserver"), active.DialectDir(ModelRoot));
        Assert.Equal("karu", ((SqlServerProvider)active.Provider).PlatformNames.Schema);
        using var without = DataSources.Select(AppWith(SqliteDef(), SqlServerDef()), ModelRoot, "sqlserver", null, env).Active;
        Assert.Null(((SqlServerProvider)without!.Provider).PlatformNames.Schema);
    }

    [Fact]
    public void Sqlserver_unset_connection_variable_is_named()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), SqlServerDef()), ModelRoot, "sqlserver", null, Env());
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.ConnectionVariableUnset, s.Error!.Kind);
        Assert.False(s.Error.IsUsageError);
        Assert.Equal("environment variable KARU_SQLSERVER_CONNECTION for data source 'sqlserver' is not set", s.Error.Message);
    }

    [Fact]
    public void Sqlserver_invalid_connection_string_is_reported_without_its_value()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), SqlServerDef()), ModelRoot, "sqlserver", null,
            Env(("KARU_SQLSERVER_CONNECTION", "Hostx=db;Password=s3cret")));
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.InvalidConnectionString, s.Error!.Kind);
        Assert.DoesNotContain("s3cret", s.Error.Message);
        Assert.Contains("KARU_SQLSERVER_CONNECTION", s.Error.Message);
    }

    [Fact]
    public void Database_option_is_refused_for_sqlserver()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), SqlServerDef()), ModelRoot, "sqlserver", "x.db", Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection)));
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.DatabaseOptionNotSqlite, s.Error!.Kind);
        Assert.True(s.Error.IsUsageError);
        Assert.Equal("--database applies only to sqlite data sources; data source 'sqlserver' is sqlserver", s.Error.Message);
    }

    private const string ReadVariable = "KARU_SQLSERVER_READ";
    private static DataSourceDef ReaderDef() => SqlServerDef() with { ReadOnlyConnectionEnv = ReadVariable };

    [Fact]
    public void Sqlserver_read_only_variable_is_read_when_the_runtime_asks_and_the_provider_has_a_reader()
    {
        var env = Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection), (ReadVariable, MssqlConnection + ";Connect Timeout=1"));
        using var with = DataSources.Select(AppWith(SqliteDef(), ReaderDef()), ModelRoot, "sqlserver", null, env, readOnlySession: true).Active;
        Assert.NotNull(with);
        // The reader exists: opening the session tries the (unreachable) server instead of refusing for lack of a string.
        var failure = Record.Exception(() => with!.Provider.OpenReadOnlySession().Dispose());
        Assert.False(failure is InvalidOperationException { Message: "no read-only connection string" });
    }

    [Fact]
    public void Sqlserver_read_only_variable_unset_is_named_with_the_data_source()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), ReaderDef()), ModelRoot, "sqlserver", null,
            Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection)), readOnlySession: true);
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.ConnectionVariableUnset, s.Error!.Kind);
        Assert.False(s.Error.IsUsageError);
        Assert.Equal($"environment variable {ReadVariable} for data source 'sqlserver' is not set", s.Error.Message);

        var blank = DataSources.Select(AppWith(SqliteDef(), ReaderDef()), ModelRoot, "sqlserver", null,
            Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection), (ReadVariable, "  ")), readOnlySession: true);
        Assert.Equal(DataSourceErrorKind.ConnectionVariableUnset, blank.Error!.Kind);
    }

    [Fact]
    public void Sqlserver_read_only_variable_missing_from_a_code_built_model_names_the_key()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), SqlServerDef()), ModelRoot, "sqlserver", null,
            Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection)), readOnlySession: true);
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.ConnectionVariableUnset, s.Error!.Kind);
        Assert.Contains("readOnlyConnectionEnv", s.Error.Message);
        Assert.Contains("'sqlserver'", s.Error.Message);
    }

    [Fact]
    public void Sqlserver_invalid_read_only_string_names_only_its_variable()
    {
        var s = DataSources.Select(AppWith(SqliteDef(), ReaderDef()), ModelRoot, "sqlserver", null,
            Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection), (ReadVariable, "Hostx=db;Password=secret")), readOnlySession: true);
        Assert.Null(s.Active);
        Assert.Equal(DataSourceErrorKind.InvalidConnectionString, s.Error!.Kind);
        Assert.Equal($"environment variable {ReadVariable} for data source 'sqlserver' does not hold a valid connection string", s.Error.Message);
        Assert.DoesNotContain("secret", s.Error.Message);
        Assert.DoesNotContain("KARU_SQLSERVER_CONNECTION", s.Error.Message);
    }

    [Fact]
    public void Sqlserver_read_only_variable_is_not_read_without_the_flag()
    {
        // Migrate does not need the reader: the variable is unset, or invalid, and selection still succeeds.
        foreach (var env in new[] { Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection)),
                     Env(("KARU_SQLSERVER_CONNECTION", MssqlConnection), (ReadVariable, "Hostx=db;Password=secret")) })
        {
            var s = DataSources.Select(AppWith(SqliteDef(), ReaderDef()), ModelRoot, "sqlserver", null, env);
            using var active = s.Active;
            Assert.Null(s.Error);
            var provider = Assert.IsType<SqlServerProvider>(active!.Provider);
            Assert.Equal("no read-only connection string", Assert.Throws<InvalidOperationException>(() => provider.OpenReadOnlySession()).Message);
        }
    }

    [Fact]
    public void Read_only_flag_changes_nothing_for_sqlite_and_postgresql()
    {
        var env = Env(("KARU_POSTGRES_CONNECTION", Connection));
        var model = AppWith(SqliteDef(), PostgresDef());
        using (var sqlite = DataSources.Select(model, ModelRoot, "default", null, env, readOnlySession: true).Active)
            Assert.IsType<SqliteProvider>(sqlite!.Provider);
        using (var postgres = DataSources.Select(model, ModelRoot, "postgres", null, env, readOnlySession: true).Active)
            Assert.IsType<PostgreSqlProvider>(postgres!.Provider);
        var unset = DataSources.Select(AppWith(SqliteDef(), PostgresDef()), ModelRoot, "postgres", null, Env(), readOnlySession: true);
        Assert.Equal("environment variable KARU_POSTGRES_CONNECTION for data source 'postgres' is not set", unset.Error!.Message);
    }

    [Fact]
    public void Probes_follow_declaration_order_once_per_dialect()
    {
        var probes = DataSources.Probes(AppWith(SqliteDef(), SqlServerDef(), PostgresDef(), SqliteDef("other")));
        Assert.Equal(["sqlite", "sqlserver", "postgresql"], probes.Select(p => p.Name));
    }
}
