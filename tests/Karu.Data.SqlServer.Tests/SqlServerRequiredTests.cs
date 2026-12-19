namespace Karu.Data.SqlServer.Tests;

/// <summary>The skip rule of <c>KARU_TEST_SQLSERVER_REQUIRED</c> (design D5 of add-sqlserver-sample-and-ci): a missing server skips
/// the SQL Server tests, unless the flag is exactly <c>true</c>, which makes them fail instead.</summary>
public sealed class SqlServerRequiredTests
{
    const string Reason = "KARU_TEST_SQLSERVER is not set; SQL Server tests skipped";

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(null, "")]
    [InlineData("", "false")]
    public void No_connection_and_no_flag_skips_with_the_reason(string? connection, string? required)
    {
        Assert.Equal(Reason, SqlServerTestLogin.SkipReasonFor(connection, required));
        Assert.Equal(Reason, SqlServerTestLogin.SkipReason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void The_flag_true_does_not_skip(string? connection) =>
        Assert.Null(SqlServerTestLogin.SkipReasonFor(connection, "true"));

    [Theory]
    [InlineData("TRUE")]
    [InlineData("True")]
    [InlineData("1")]
    [InlineData(" true")]
    public void Only_the_exact_text_true_counts(string required) =>
        Assert.Equal(Reason, SqlServerTestLogin.SkipReasonFor(null, required));

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    [InlineData("1")]
    public void A_named_server_does_not_skip(string? required) =>
        Assert.Null(SqlServerTestLogin.SkipReasonFor("Server=localhost,1433;Database=karu", required));

    [Fact]
    public void Without_a_server_the_login_fails_naming_the_variable()
    {
        if (SqlServerTestLogin.ServerConnectionString is not null) return;
        var error = Assert.Throws<InvalidOperationException>(() => new SqlServerTestLogin());
        Assert.Contains("KARU_TEST_SQLSERVER", error.Message);
        Assert.Contains("KARU_TEST_SQLSERVER", Assert.Throws<InvalidOperationException>(() => new TestDb()).Message);
        Assert.Contains("KARU_TEST_SQLSERVER", Assert.Throws<InvalidOperationException>(() => new Karu.Tests.TestDb()).Message);
    }
}
