using Dapper;
using System.Data.Common;
using Karu.Data.SqlServer;

namespace Karu.Data.SqlServer.Tests;

/// <summary>design D10: the connection string is validated up front and never shown.</summary>
public class SqlServerConnectionFactoryTests
{
    [Theory]
    [InlineData("Server=localhost;Bogus Keyword=secret")]
    [InlineData("Server=localhost;Password=hunter2;Connect Timeout=not-a-number")]
    [InlineData("this is not a connection string")]
    public void An_invalid_connection_string_throws_ArgumentException_in_the_constructor(string connectionString)
    {
        var ex = Assert.Throws<ArgumentException>(() => new SqlServerConnectionFactory(connectionString));
        Assert.Equal("connectionString", ex.ParamName);
        Assert.DoesNotContain("secret", ex.ToString());
        Assert.DoesNotContain("hunter2", ex.ToString());
        Assert.DoesNotContain("not-a-number", ex.ToString());
    }

    [Theory]
    [InlineData("Server=localhost;Bogus Keyword=secret")]
    [InlineData("Server=localhost;Password=secret;Connect Timeout=not-a-number")]
    [InlineData("this is not a connection string")]
    public void An_invalid_read_only_string_names_no_value(string readOnly)
    {
        var ex = Assert.Throws<ArgumentException>(() => new SqlServerConnectionFactory("Server=localhost", readOnly));
        Assert.StartsWith("The SQL Server read-only connection string is not valid.", ex.Message);
        Assert.Equal("readOnlyConnectionString", ex.ParamName);
        Assert.DoesNotContain("secret", ex.ToString());
        Assert.DoesNotContain("not-a-number", ex.ToString());
        Assert.DoesNotContain("Bogus", ex.ToString());
        var provider = Assert.Throws<ArgumentException>(() => new SqlServerProvider("Server=localhost", null, readOnly));
        Assert.DoesNotContain("secret", provider.ToString());
    }

    [Fact]
    public void A_lazy_read_only_string_is_not_asked_for_until_a_read_only_connection_is_needed_and_is_validated_then()
    {
        var asked = 0;
        using var factory = new SqlServerConnectionFactory("Server=localhost", () => { asked++; return "Server=localhost;Bogus Keyword=secret"; });
        Assert.Equal(0, asked);
        var ex = Assert.Throws<ArgumentException>(() => factory.OpenReadOnly());
        Assert.Equal("The SQL Server read-only connection string is not valid. (Parameter 'readOnlyConnectionString')", ex.Message);
        Assert.DoesNotContain("secret", ex.ToString());
        Assert.Equal(1, asked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_read_only_string_throws_when_a_read_only_session_is_opened(string? readOnly)
    {
        using var factory = new SqlServerConnectionFactory("Server=localhost", readOnly);
        Assert.Equal("no read-only connection string", Assert.Throws<InvalidOperationException>(() => factory.OpenReadOnly()).Message);
        using var lazy = new SqlServerConnectionFactory("Server=localhost", () => readOnly);
        Assert.Equal("no read-only connection string", Assert.Throws<InvalidOperationException>(() => lazy.OpenReadOnly()).Message);
    }

    [DbFact]
    public void Disposing_the_provider_clears_the_pool_of_the_read_only_login_so_it_can_be_dropped()
    {
        using var login = new SqlServerTestLogin();
        var reader = login.CreateReader();
        var provider = new SqlServerProvider(login.ConnectionString, null, reader.ConnectionString);
        using (var session = provider.OpenReadOnlySession()) Assert.Equal(System.Data.ConnectionState.Open, session.Connection.State);
        provider.Dispose();
        var open = 0;
        SqlServerTestLogin.Admin(c => open = c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE login_name = @n", new { n = reader.Name }));
        Assert.Equal(0, open);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Without_a_connection_string_the_factory_exists_but_does_not_open(string? connectionString)
    {
        using var factory = new SqlServerConnectionFactory(connectionString);
        Assert.Equal("no connection string", Assert.Throws<InvalidOperationException>(() => factory.Open()).Message);
    }

    [DbFact]
    public void A_wrong_password_fails_and_the_message_does_not_contain_a_password()
    {
        using var db = new TestDb();
        const string wrong = "Wr0ng-Passw0rd-Marker";
        using var provider = new SqlServerProvider(SqlServerConnectionFactory.WithLogin(db.ConnectionString, db.Name, wrong));
        var ex = Assert.ThrowsAny<DbException>(() => provider.Connections.Open());
        Assert.Contains(db.Name, ex.Message); // the login is named...
        foreach (var password in new[] { wrong, db.Password })
        {
            Assert.DoesNotContain(password, ex.Message);
            Assert.DoesNotContain(password, ex.ToString());
        }
    }

    [DbFact]
    public void A_connection_opens_as_the_test_login_and_the_provider_clears_its_pool_on_dispose()
    {
        using var db = new TestDb();
        using (var c = db.Open()) Assert.Equal(System.Data.ConnectionState.Open, c.State);
        db.Provider.Dispose();
        using var again = new SqlServerProvider(db.ConnectionString);
        using var d = again.Connections.Open();
        Assert.Equal(System.Data.ConnectionState.Open, d.State);
    }
}
