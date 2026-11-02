using Karu.Data.Dialect;
using Karu.Data.SqlKata;

namespace Karu.Data.PostgreSql;

/// <summary>
/// PostgreSQL dialect provider (ADR-0021). Without a connection string it still renders DDL and SQL, but
/// <c>Connections.Open()</c> throws. Disposing it closes the pooled connections of its data source.
/// </summary>
public sealed class PostgreSqlProvider : IDialectProvider, IDisposable
{
    public const string DialectName = "postgresql";

    private readonly PostgreSqlConnectionFactory _connections;

    public PostgreSqlProvider(string? connectionString)
    {
        _connections = new PostgreSqlConnectionFactory(connectionString);
        Types = new PostgreSqlTypeMapper();
        Ddl = new PostgreSqlDdlGenerator(Types);
    }

    public string Name => DialectName;

    // 65535 bind parameters is the protocol limit; System.Decimal holds every value of precision 28 exactly.
    public DialectLimits Limits { get; } = new(MaxParameters: 65535, MaxDecimalPrecision: 28);

    public IConnectionFactory Connections => _connections;
    public IValueConverter Values { get; } = new PostgreSqlValueConverter();
    public ITypeMapper Types { get; }
    public IDdlGenerator Ddl { get; }
    public IJournalSql Journal { get; } = new PostgreSqlJournalSql();
    public IMigrationSessionSql MigrationSession { get; } = new PostgreSqlMigrationSessionSql();

    public IQueryCompiler QueryCompiler { get; } = new SqlKataQueryCompiler(KataDialect.PostgreSql);
    public IWriteBuilder Writes { get; } = new PostgreSqlWriteBuilder();
    public IDbErrorMapper Errors { get; } = new PostgreSqlErrorMapper();

    /// <summary>No-op: values bind as driver-native types (dates as DateOnly, datetimes as DateTimeOffset).</summary>
    public void RegisterTypeHandlers() { }

    public void Dispose() => _connections.Dispose();
}
