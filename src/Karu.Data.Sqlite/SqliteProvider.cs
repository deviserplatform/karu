using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.SqlKata;
using System.Data.Common;
using Dapper;

namespace Karu.Data.Sqlite;

/// <summary>SQLite dialect provider (ADR-0021).</summary>
public sealed class SqliteProvider : IDialectProvider
{
    public const string DialectName = "sqlite";

    public SqliteProvider(string databaseFile)
    {
        Connections = new SqliteConnectionFactory(databaseFile);
        PlatformMigrations = new SqlitePlatformMigrationProvider(Connections);
        Types = new SqliteTypeMapper();
        Ddl = new SqliteDdlGenerator(Types);
    }

    public string Name => DialectName;

    // SQLITE_MAX_VARIABLE_NUMBER defaults to 32766 since 3.32; REAL keeps up to 15 significant digits exact.
    public DialectLimits Limits { get; } = new(MaxParameters: 32766, MaxDecimalPrecision: 15);

    public IConnectionFactory Connections { get; }

    public DbTransaction BeginReadTransaction(DbConnection connection) =>
        ((Microsoft.Data.Sqlite.SqliteConnection)connection).BeginTransaction(deferred: true);

    public DbTransaction BeginWriteTransaction(DbConnection connection, TimeSpan timeout)
    {
        var sqlite = (Microsoft.Data.Sqlite.SqliteConnection)connection;
        var previous = sqlite.DefaultTimeout;
        sqlite.DefaultTimeout = Math.Max(1, checked((int)Math.Ceiling(timeout.TotalSeconds)));
        try { return sqlite.BeginTransaction(deferred: false); }
        catch (Microsoft.Data.Sqlite.SqliteException error) when (error.SqliteErrorCode is 5 or 6)
        { throw new Karu.Data.Approvals.ApprovalBusyException(error); }
        finally { sqlite.DefaultTimeout = previous; }
    }
    public IValueConverter Values { get; } = new SqliteValueConverter();
    public ITypeMapper Types { get; }
    public IDdlGenerator Ddl { get; }
    public IJournalSql Journal { get; } = new SqliteJournalSql();
    public IMigrationSessionSql MigrationSession { get; } = new SqliteMigrationSessionSql();
    public IPlatformMigrationProvider PlatformMigrations { get; }
    public IPlatformSql PlatformSql { get; } = new SqlitePlatformSql();

    public IQueryCompiler QueryCompiler { get; } = new SqlKataQueryCompiler();
    public IWriteBuilder Writes { get; } = new SqliteWriteBuilder();
    public IDbErrorMapper Errors { get; } = new SqliteErrorMapper();

    public void RegisterTypeHandlers() => TypeHandlers.Register();
}
