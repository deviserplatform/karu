namespace Karu.Data.SqlServer.Tests;

/// <summary>A fact that needs a SQL Server; reported as skipped when <c>KARU_TEST_SQLSERVER</c> is unset or empty (design D16).</summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (SqlServerTestLogin.ServerConnectionString is null) Skip = SqlServerTestLogin.SkipReason;
    }
}

/// <summary>A theory that needs a SQL Server; reported as skipped when <c>KARU_TEST_SQLSERVER</c> is unset or empty (design D16).</summary>
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (SqlServerTestLogin.ServerConnectionString is null) Skip = SqlServerTestLogin.SkipReason;
    }
}
