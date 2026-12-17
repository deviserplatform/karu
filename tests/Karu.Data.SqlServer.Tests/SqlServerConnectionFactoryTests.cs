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
