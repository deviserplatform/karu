using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.SqlKata;

namespace Karu.Data.SqlServer;

/// <summary>
/// SQL Server dialect provider (ADR-0047). Without a connection string it still renders DDL and SQL, but
/// <c>Connections.Open()</c> throws. Disposing it closes the pooled connections of its data source.
/// </summary>
public sealed class SqlServerProvider : IDialectProvider, IDisposable
{
    public const string DialectName = "sqlserver";

    private readonly SqlServerConnectionFactory _connections;

    public SqlServerProvider(string? connectionString, string? platformSchema = null, string? readOnlyConnectionString = null)
        : this(platformSchema, new SqlServerConnectionFactory(connectionString, readOnlyConnectionString))
    {
    }

    /// <summary>Test support: the read-only connection string is asked for on the first read-only session or check (design D9, D12).</summary>
    internal SqlServerProvider(string? connectionString, string? platformSchema, Func<string?> readOnlyConnectionString)
        : this(platformSchema, new SqlServerConnectionFactory(connectionString, readOnlyConnectionString))
    {
    }

    private SqlServerProvider(string? platformSchema, SqlServerConnectionFactory connections)
    {
        PlatformNames = platformSchema is null ? PlatformNames.Default : new PlatformNames(platformSchema);
        _connections = connections;
        Errors = new SqlServerErrorMapper(connections);
        Journal = new SqlServerJournalSql(PlatformNames);
        PlatformSql = new SqlServerPlatformSql(PlatformNames);
        QueryCompiler = new SqlKataQueryCompiler(KataDialect.SqlServer, PlatformNames, Limits.MaxParameters);
        PlatformMigrations = new SqlServerPlatformMigrationProvider(_connections, PlatformNames);
        var types = new SqlServerTypeMapper();
        Types = types;
        Ddl = new SqlServerDdlGenerator(types);
    }

    /// <summary>The platform table and journal names, qualified when a platform schema is set.</summary>
    public PlatformNames PlatformNames { get; }

    /// <summary>Design D12: the server version, snapshot isolation and platform schema checks, before anything is written.</summary>
    public IReadOnlyList<string> CheckPlatformSchema(DbConnection connection, string? dataSourceName = null) =>
        SqlServerDatabaseChecks.Check(connection, PlatformNames, dataSourceName);

    public string Name => DialectName;

    // The server accepts 2,100 parameters in one request, and SqlClient sends a statement through sp_executesql, whose @stmt and @params
    // count as two of them: 2,098 bound values is the most that runs (ParameterLimitTests). System.Decimal holds every value of
    // precision 28 exactly; an index key holds 1700 bytes and a clustered primary key 900.
    public DialectLimits Limits { get; } = new(MaxParameters: 2098, MaxDecimalPrecision: 28, MaxIndexKeyBytes: 1700, MaxPrimaryKeyBytes: 900);

    public IConnectionFactory Connections => _connections;

    /// <summary>Design D11: a snapshot read that does not wait for open writers. The connection goes back to READ COMMITTED before
    /// the next unit of work gets it from the pool (see <see cref="SnapshotReadTransaction"/>).</summary>
    public DbTransaction BeginReadTransaction(DbConnection connection) => SnapshotReadTransaction.Begin(connection);

    /// <summary>The name of the application lock every root write takes (design D11).</summary>
    internal const string WriteGateResource = "karu_write";

    /// <summary>Design D11: a transaction that holds the exclusive application lock <c>karu_write</c> until it ends. The lock is
    /// requested for <paramref name="timeout"/>; a negative result of <c>sp_getapplock</c> (-1 timeout, -2 cancelled, -3 deadlock victim,
    /// -999 error) rolls back and throws <see cref="Karu.Data.Approvals.ApprovalBusyException"/> whose cause is a
    /// <see cref="TimeoutException"/> reading <c>sp_getapplock returned &lt;r&gt;</c>.</summary>
    public DbTransaction BeginWriteTransaction(DbConnection connection, TimeSpan timeout)
    {
        var transaction = connection.BeginTransaction();
        try
        {
            var milliseconds = checked((int)timeout.TotalMilliseconds);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            // The lock wait is part of the command, so the command must outlast it.
            command.CommandTimeout = checked((int)Math.Ceiling(timeout.TotalSeconds) + 30);
            command.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'" + WriteGateResource + "', @LockMode = N'Exclusive', " +
                "@LockOwner = N'Transaction', @LockTimeout = @ms; SELECT @r;";
            var ms = command.CreateParameter();
            ms.ParameterName = "@ms";
            ms.Value = milliseconds;
            command.Parameters.Add(ms);
            var result = Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            if (result < 0)
            {
                transaction.Rollback();
                transaction.Dispose();
                throw new Karu.Data.Approvals.ApprovalBusyException(
                    new TimeoutException("sp_getapplock returned " + result.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            return transaction;
        }
        catch (Karu.Data.Approvals.ApprovalBusyException)
        {
            throw;
        }
        catch
        {
            try { transaction.Rollback(); } catch (Exception) when (connection.State != System.Data.ConnectionState.Open) { }
            transaction.Dispose();
            throw;
        }
    }

    /// <summary>Design D9: a connection of the read-only login in a READ COMMITTED transaction that is rolled back on dispose.</summary>
    /// <exception cref="InvalidOperationException">No read-only connection string was given.</exception>
    public ReadOnlySession OpenReadOnlySession() => _connections.OpenReadOnly();

    /// <summary>Design D10: the problems of the read-only login (it cannot connect, its default schema differs, it can write), or
    /// empty. Without a read-only connection string the problem says so.</summary>
    public IReadOnlyList<string> CheckReadOnlySession(string? dataSourceName = null) =>
        SqlServerReadOnlyCheck.Check(_connections, dataSourceName);

    public IValueConverter Values { get; } = new SqlServerValueConverter();
    public ITypeMapper Types { get; }
    public IDdlGenerator Ddl { get; }
    public IJournalSql Journal { get; }
    public IMigrationSessionSql MigrationSession { get; } = new SqlServerMigrationSessionSql();
    public IPlatformMigrationProvider PlatformMigrations { get; }
    public IPlatformSql PlatformSql { get; }

    public Karu.Data.Schema.ISchemaIntrospector Introspector { get; } = new SqlServerSchemaIntrospector();

    public IQueryCompiler QueryCompiler { get; }
    public IWriteBuilder Writes { get; } = new SqlServerWriteBuilder();
    public IDbErrorMapper Errors { get; }

    /// <summary>Design D7: the rows the statement itself changed, read as <c>@@ROWCOUNT</c> in the same batch. The driver's count is
    /// the sum of the trigger's statements too, unless the trigger sets <c>NOCOUNT</c>, and an update of a missing row would then
    /// look like a success. A unique or foreign key violation still raises: the error comes before the <c>SELECT</c>.</summary>
    public int AffectedRows(DbConnection connection, CompiledSql statement, DbTransaction? transaction) =>
        connection.ExecuteScalar<int>(statement.Sql + ";\nSELECT @@ROWCOUNT;", new DynamicParameters(statement.Parameters), transaction);

    /// <summary>No-op: values bind as driver-native types (dates as DateOnly, datetimes as DateTimeOffset, uuids as Guid).</summary>
    public void RegisterTypeHandlers() { }

    public void Dispose() => _connections.Dispose();
}
