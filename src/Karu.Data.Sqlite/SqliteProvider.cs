using Karu.Data.Dialect;

namespace Karu.Data.Sqlite;

/// <summary>SQLite dialect provider (ADR-0021). Query compiler, write builder and error mapper arrive in group 7.</summary>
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

    public IQueryCompiler QueryCompiler => throw new NotImplementedException("Query compiler: task group 7");
    public IWriteBuilder Writes => throw new NotImplementedException("Write builder: task group 7");
    public IDbErrorMapper Errors => throw new NotImplementedException("Error mapper: task group 7");

    public void RegisterTypeHandlers() => TypeHandlers.Register();
}
