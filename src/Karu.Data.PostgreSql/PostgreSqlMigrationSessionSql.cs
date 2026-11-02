using Karu.Data.Dialect;

namespace Karu.Data.PostgreSql;

/// <summary>Design D10: nothing to do. DDL is transactional and foreign keys are enforced per statement.</summary>
public sealed class PostgreSqlMigrationSessionSql : IMigrationSessionSql
{
    public string? BeforeScript => null;
    public string? ForeignKeyCheck => null;
    public string? AfterScript => null;
}
