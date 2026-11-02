using Karu.Data.Dialect;

namespace Karu.Data.Sqlite;

/// <summary>
/// Design D10: SQLite ignores <c>PRAGMA foreign_keys</c> inside a transaction, and rebuilding a referenced table fails
/// with enforcement on. So enforcement is off for the script's transaction, every reference is checked before commit,
/// and enforcement is turned back on afterwards.
/// </summary>
public sealed class SqliteMigrationSessionSql : IMigrationSessionSql
{
    public string? BeforeScript => "PRAGMA foreign_keys = OFF;";
    public string? ForeignKeyCheck => "PRAGMA foreign_key_check;";
    public string? AfterScript => "PRAGMA foreign_keys = ON;";
}
