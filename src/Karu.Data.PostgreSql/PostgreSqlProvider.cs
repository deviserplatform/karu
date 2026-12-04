using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.SqlKata;
using System.Data.Common;
using Dapper;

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
        PlatformMigrations = new PostgreSqlPlatformMigrationProvider(_connections);
        Types = new PostgreSqlTypeMapper();
        Ddl = new PostgreSqlDdlGenerator(Types);
    }

    public string Name => DialectName;

    // 65535 bind parameters is the protocol limit; System.Decimal holds every value of precision 28 exactly.
    public DialectLimits Limits { get; } = new(MaxParameters: 65535, MaxDecimalPrecision: 28);

    public IConnectionFactory Connections => _connections;

    public ReadOnlySession OpenReadOnlySession() => _connections.OpenReadOnly();

    public DbTransaction BeginReadTransaction(DbConnection connection) => connection.BeginTransaction(System.Data.IsolationLevel.RepeatableRead);

    public DbTransaction BeginWriteTransaction(DbConnection connection, TimeSpan timeout)
    {
        var transaction = connection.BeginTransaction();
        try
        {
            var milliseconds = checked((int)timeout.TotalMilliseconds);
            connection.Execute("SELECT set_config('lock_timeout', @timeout, true)", new { timeout = milliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "ms" }, transaction: transaction);
            connection.Execute("SELECT pg_advisory_xact_lock(721947104)", transaction: transaction);
            return transaction;
        }
        catch (Npgsql.PostgresException error) when (error.SqlState == "55P03")
        {
            transaction.Rollback();
            transaction.Dispose();
            throw new Karu.Data.Approvals.ApprovalBusyException(error);
        }
        catch
        {
            transaction.Rollback();
            transaction.Dispose();
            throw;
        }
    }
    public IValueConverter Values { get; } = new PostgreSqlValueConverter();
    public ITypeMapper Types { get; }
    public IDdlGenerator Ddl { get; }
    public IJournalSql Journal { get; } = new PostgreSqlJournalSql();
    public IMigrationSessionSql MigrationSession { get; } = new PostgreSqlMigrationSessionSql();
    public IPlatformMigrationProvider PlatformMigrations { get; }
    public IPlatformSql PlatformSql { get; } = new PostgreSqlPlatformSql();
    public Karu.Data.Schema.ISchemaIntrospector Introspector { get; } = new PostgreSqlSchemaIntrospector();

    public IQueryCompiler QueryCompiler { get; } = new SqlKataQueryCompiler(KataDialect.PostgreSql);
    public IWriteBuilder Writes { get; } = new PostgreSqlWriteBuilder();
    public IDbErrorMapper Errors { get; } = new PostgreSqlErrorMapper();

    /// <summary>No-op: values bind as driver-native types (dates as DateOnly, datetimes as DateTimeOffset).</summary>
    public void RegisterTypeHandlers() { }

    public void Dispose() => _connections.Dispose();
}
