namespace Karu.Data.PostgreSql.Tests;

/// <summary>A fact that needs a PostgreSQL server; reported as skipped when <c>KARU_TEST_POSTGRES</c> is unset (design D8).</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (PgSchema.ServerConnectionString is null) Skip = PgSchema.SkipReason;
    }
}

/// <summary>A theory that needs a PostgreSQL server; reported as skipped when <c>KARU_TEST_POSTGRES</c> is unset (design D8).</summary>
public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (PgSchema.ServerConnectionString is null) Skip = PgSchema.SkipReason;
    }
}
