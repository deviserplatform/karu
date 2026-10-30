using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Data source selection at startup (task 7.1): <c>--datasource</c>/KARU_DATASOURCE, selection errors (exit 2),
/// an unreachable or refusing server (exit 3), and serving from PostgreSQL with the startup log naming the dialect.</summary>
public class DataSourceStartupTests
{
    private const string Password = "wrong-s3cret";

    /// <summary>The refs fixture with a <c>postgres</c> data source on <paramref name="variable"/>, migrations for both dialects.</summary>
    private static string ModelWithPostgres(string variable) =>
        TestSupport.CopyFixture("catalogue-refs", m => TestSupport.AddPostgresDataSource(m, variable));

    private static Func<string, string?> Env(params (string Name, string? Value)[] vars) =>
        n => n == "KARU_MODEL_COMMIT" ? "test" : vars.FirstOrDefault(v => v.Name == n).Value;

    private static RuntimeStartupException Fails(RuntimeOptions options, Func<string, string?> env, int code, CapturingLoggerProvider? logs = null)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() =>
            RuntimeHost.Build(options, [], logs is null ? null : b => b.AddProvider(logs), env));
        Assert.True(code == ex.ExitCode, $"exit {ex.ExitCode}: {ex.Message}");
        return ex;
    }

    [Fact]
    public void Options_parse_datasource_argument_then_environment()
    {
        Assert.Equal("postgres", RuntimeOptions.Parse(["--model", "m", "--datasource", "postgres"], _ => null).DataSource);
        Assert.Equal("postgres", RuntimeOptions.Parse(["--model", "m", "--datasource=postgres"], n => n == "KARU_DATASOURCE" ? "other" : null).DataSource);
        Assert.Equal("staging", RuntimeOptions.Parse(["--model", "m"], n => n == "KARU_DATASOURCE" ? "staging" : null).DataSource);
        Assert.Null(RuntimeOptions.Parse(["--model", "m"], n => n == "KARU_DATASOURCE" ? " " : null).DataSource);
        Assert.Null(RuntimeOptions.Parse(["--model", "m"], _ => null).DataSource);
        Assert.Equal(2, Assert.Throws<RuntimeStartupException>(() => RuntimeOptions.Parse(["--model", "m", "--datasource"], _ => null)).ExitCode);
        Assert.Equal(2, Assert.Throws<RuntimeStartupException>(() => RuntimeOptions.Parse(["--model", "m", "--datasource="], _ => null)).ExitCode);
    }

    [Fact]
    public void Unknown_data_source_exits_with_2_listing_the_declared_ones()
    {
        var variable = TestSupport.NewConnectionVariable();
        var ex = Fails(new RuntimeOptions(ModelWithPostgres(variable), DataSource: "staging"), Env(), 2);
        var m = Assert.Single(ex.Messages);
        Assert.Contains("'staging' is not declared", m);
        Assert.Contains("default, postgres", m);
    }

    [Fact]
    public void Karu_datasource_variable_selects_when_no_option_is_given()
    {
        var variable = TestSupport.NewConnectionVariable();
        var ex = Fails(new RuntimeOptions(ModelWithPostgres(variable)), Env(("KARU_DATASOURCE", "staging")), 2);
        Assert.Contains("'staging' is not declared", Assert.Single(ex.Messages));
    }

    [Fact]
    public void Unset_connection_variable_exits_with_2_naming_it()
    {
        var variable = TestSupport.NewConnectionVariable();
        var ex = Fails(new RuntimeOptions(ModelWithPostgres(variable), DataSource: "postgres"), Env(), 2);
        Assert.Equal($"environment variable {variable} for data source 'postgres' is not set", Assert.Single(ex.Messages));
    }

    [Fact]
    public void Database_option_on_postgresql_exits_with_2()
    {
        var variable = TestSupport.NewConnectionVariable();
        var ex = Fails(new RuntimeOptions(ModelWithPostgres(variable), Database: "x.db", DataSource: "postgres"),
            Env((variable, "Host=127.0.0.1;Port=1")), 2);
        Assert.Contains("--database applies only to sqlite data sources", Assert.Single(ex.Messages));
    }

    [Fact]
    public void Server_unreachable_exits_with_3_saying_the_data_source_cannot_be_reached()
    {
        var variable = TestSupport.NewConnectionVariable();
        var model = ModelWithPostgres(variable);
        var ex = Fails(new RuntimeOptions(model, DataSource: "postgres"),
            Env((variable, "Host=127.0.0.1;Port=1;Username=karu;Password=karu;Database=karu;Timeout=5")), 3);
        var m = Assert.Single(ex.Messages);
        Assert.StartsWith("Data source 'postgres' cannot be reached: ", m);
        Assert.DoesNotContain(ex.Messages, x => x.Contains("not been applied"));
        Assert.DoesNotContain("Password", m, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public void Connection_string_with_a_password_refused_login_exits_non_zero_without_the_password()
    {
        var variable = TestSupport.NewConnectionVariable();
        var model = ModelWithPostgres(variable);
        var logs = new CapturingLoggerProvider();
        var wrong = PgSchema.With(PgSchema.ServerConnectionString!, "Password", Password);
        var ex = Fails(new RuntimeOptions(model, DataSource: "postgres"), Env((variable, wrong)), 3, logs);
        var m = Assert.Single(ex.Messages);
        Assert.StartsWith("Data source 'postgres' cannot be reached: ", m);
        Assert.DoesNotContain(Password, ex.Message);
        Assert.DoesNotContain(ex.Messages, x => x.Contains("s3cret"));
        Assert.DoesNotContain(ex.ToString(), "s3cret");
        Assert.DoesNotContain(logs.Messages, x => x.Contains("s3cret"));
    }

    [PostgresFact]
    public void Serving_from_postgresql_selected_by_karu_datasource_logs_dialect_postgresql()
    {
        var variable = TestSupport.NewConnectionVariable();
        var model = ModelWithPostgres(variable);
        using var schema = new PgSchema();
        TestSupport.MigratePostgres(model, schema.ConnectionString);
        var logs = new CapturingLoggerProvider();
        using var app = RuntimeHost.Build(new RuntimeOptions(model), [], b => b.AddProvider(logs),
            Env(("KARU_DATASOURCE", "postgres"), (variable, schema.ConnectionString)));
        var line = Assert.Single(logs.Messages, l => l.StartsWith("Karu runtime starting"));
        Assert.Contains("data source postgres, dialect postgresql", line);
        Assert.DoesNotContain(logs.Messages, l => l.Contains(schema.ConnectionString) || l.Contains("Password="));
    }

    [PostgresFact]
    public void Postgresql_database_missing_a_script_exits_with_3_naming_it()
    {
        var variable = TestSupport.NewConnectionVariable();
        var model = ModelWithPostgres(variable);
        using var schema = new PgSchema();
        TestSupport.MigratePostgres(model, schema.ConnectionString);
        File.WriteAllText(Path.Combine(model, "migrations", "postgresql", "0002_extra.sql"), "-- extra\nCREATE TABLE extra (id bigint);\n");
        var ex = Fails(new RuntimeOptions(model, DataSource: "postgres"), Env((variable, schema.ConnectionString)), 3);
        Assert.Contains(ex.Messages, m => m.Contains("0002_extra.sql") && m.Contains("not been applied"));
    }
}
