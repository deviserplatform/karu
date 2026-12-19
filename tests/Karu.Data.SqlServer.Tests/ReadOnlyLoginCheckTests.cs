using Dapper;
using Karu.Data.Dialect;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Design D10: the startup check of the read-only login, with four logins and the failures it must not leak.</summary>
public class ReadOnlyLoginCheckTests
{
    private static string Connection(SqlServerTestLogin login) => login.ConnectionString;

    private static (SqlServerTestLogin Login, SqlServerProvider Provider) Setup(Func<SqlServerTestLogin, string> readOnly)
    {
        var login = new SqlServerTestLogin();
        try
        {
            using var admin = new SqlServerConnectionFactory(login.ConnectionString);
            using (var c = admin.Open())
            {
                Exec(c, "CREATE TABLE catalogue_brand (id bigint PRIMARY KEY, name nvarchar(200) NOT NULL)");
                Exec(c, "INSERT INTO catalogue_brand (id, name) VALUES (1, N'Lumina')");
            }
            return (login, new SqlServerProvider(login.ConnectionString, null, readOnly(login)));
        }
        catch
        {
            login.Dispose();
            throw;
        }
    }

    private static void Done(SqlServerTestLogin login, SqlServerProvider provider)
    {
        provider.Dispose();
        login.Dispose();
    }

    [DbFact]
    public void A_db_datareader_login_with_the_application_schema_has_no_problem()
    {
        var (login, provider) = Setup(l => l.CreateReader().ConnectionString);
        try { Assert.Empty(provider.CheckReadOnlySession("sql")); }
        finally { Done(login, provider); }
    }

    [DbFact]
    public void The_applications_own_login_is_refused_naming_a_permission()
    {
        var (login, provider) = Setup(Connection);
        try
        {
            var problem = Assert.Single(provider.CheckReadOnlySession("sql"));
            Assert.StartsWith("Data source 'sql': the login of readOnlyConnectionEnv can write (", problem);
            Assert.EndsWith("); sql queries need a login that can only read. Give its database user the role db_datareader and nothing else.", problem);
            // Database-level permissions come before schema ones: the test login holds CREATE TABLE there.
            Assert.Contains("(CREATE ", problem);
            Assert.Contains(" on database)", problem);
        }
        finally { Done(login, provider); }
    }

    [DbFact]
    public void A_reader_with_INSERT_on_one_table_is_refused_naming_it()
    {
        var (login, provider) = Setup(l => l.CreateReader(grantInsertOn: "catalogue_brand").ConnectionString);
        try
        {
            Assert.Equal("Data source 'sql': the login of readOnlyConnectionEnv can write (INSERT on catalogue_brand); " +
                         "sql queries need a login that can only read. Give its database user the role db_datareader and nothing else.",
                Assert.Single(provider.CheckReadOnlySession("sql")));
        }
        finally { Done(login, provider); }
    }

    [DbFact]
    public void A_reader_with_another_default_schema_is_refused_naming_both_schemas()
    {
        var (login, provider) = Setup(l => l.CreateReader(defaultSchema: "dbo").ConnectionString);
        try
        {
            var problem = Assert.Single(provider.CheckReadOnlySession("sql"));
            Assert.StartsWith($"Data source 'sql': the read-only login's default schema is 'dbo', but the application's tables are in '{login.Name}'. Set it with: ALTER USER [r_", problem);
            Assert.EndsWith($"] WITH DEFAULT_SCHEMA = [{login.Name}];", problem);
        }
        finally { Done(login, provider); }
    }

    [DbFact]
    public void A_login_that_cannot_connect_names_the_error_number_and_nothing_of_the_connection_string()
    {
        var (login, provider) = Setup(l => SqlServerConnectionFactory.WithLogin(l.ConnectionString, "no_such_login_secret", "Passw0rd-secret-Aa1!"));
        try
        {
            var problem = Assert.Single(provider.CheckReadOnlySession("sql"));
            Assert.Equal("Data source 'sql': the login of readOnlyConnectionEnv cannot connect (SQL Server error 18456).", problem);
            Assert.DoesNotContain("secret", problem);
            Assert.DoesNotContain("no_such_login", problem);
        }
        finally { Done(login, provider); }
    }

    [DbFact]
    public void Without_a_data_source_name_the_message_says_default()
    {
        var (login, provider) = Setup(Connection);
        try { Assert.StartsWith("Data source 'default': ", Assert.Single(provider.CheckReadOnlySession())); }
        finally { Done(login, provider); }
    }

    [Fact]
    public void Without_a_read_only_connection_string_the_problem_says_so()
    {
        using var provider = new SqlServerProvider("Server=localhost");
        Assert.Equal("Data source 'sql': readOnlyConnectionEnv has no connection string; sql queries need a login that can only read.",
            Assert.Single(provider.CheckReadOnlySession("sql")));
    }

    private sealed class DeadlockVictim : Exception;

    [Fact]
    public void A_deadlock_victim_check_runs_again_after_a_growing_wait()
    {
        var runs = 0;
        var waits = new List<TimeSpan>();
        var result = SqlServerReadOnlyCheck.RetryDeadlocks(
            () => ++runs < SqlServerReadOnlyCheck.Attempts ? throw new DeadlockVictim() : "done", e => e is DeadlockVictim, waits.Add);
        Assert.Equal("done", result);
        Assert.Equal(SqlServerReadOnlyCheck.Attempts, runs);
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)], waits);
    }

    [Fact]
    public void The_last_deadlock_propagates()
    {
        var runs = 0;
        Assert.Throws<DeadlockVictim>(() => SqlServerReadOnlyCheck.RetryDeadlocks<string>(
            () => { runs++; throw new DeadlockVictim(); }, e => e is DeadlockVictim, _ => { }));
        Assert.Equal(SqlServerReadOnlyCheck.Attempts, runs);
    }

    [Fact]
    public void Another_failure_is_not_run_again()
    {
        var runs = 0;
        Assert.Throws<InvalidOperationException>(() => SqlServerReadOnlyCheck.RetryDeadlocks<string>(
            () => { runs++; throw new InvalidOperationException(); }, e => e is DeadlockVictim, _ => Assert.Fail("no wait")));
        Assert.Equal(1, runs);
    }

    [Fact]
    public void The_default_member_of_the_other_providers_is_empty()
    {
        IDialectProvider sqlite = new Karu.Data.Sqlite.SqliteProvider("Data Source=:memory:");
        Assert.Empty(sqlite.CheckReadOnlySession("sql"));
    }
}
