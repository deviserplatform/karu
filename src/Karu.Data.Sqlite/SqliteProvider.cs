using Karu.Data.Dialect;
using Karu.Data.SqlKata;

namespace Karu.Data.Sqlite;

/// <summary>SQLite dialect provider (ADR-0021).</summary>
public sealed class SqliteProvider : IDialectProvider
{
    public const string DialectName = "sqlite";

    public SqliteProvider(string databaseFile)
    {
        Connections = new SqliteConnectionFactory(databaseFile);
        Types = new SqliteTypeMapper();
        Ddl = new SqliteDdlGenerator(Types);
    }

    public string Name => DialectName;

    // SQLITE_MAX_VARIABLE_NUMBER defaults to 32766 since 3.32; REAL keeps up to 15 significant digits exact.
    public DialectLimits Limits { get; } = new(MaxParameters: 32766, MaxDecimalPrecision: 15);

    public IConnectionFactory Connections { get; }
    public IValueConverter Values { get; } = new SqliteValueConverter();
    public ITypeMapper Types { get; }
    public IDdlGenerator Ddl { get; }
    public IJournalSql Journal { get; } = new SqliteJournalSql();
    public IMigrationSessionSql MigrationSession { get; } = new SqliteMigrationSessionSql();

    public IQueryCompiler QueryCompiler { get; } = new SqlKataQueryCompiler();
    public IWriteBuilder Writes { get; } = new SqliteWriteBuilder();
    public IDbErrorMapper Errors { get; } = new SqliteErrorMapper();

    public void RegisterTypeHandlers() => TypeHandlers.Register();
}
