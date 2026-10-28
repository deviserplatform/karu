using Karu.Data.Dialect;

namespace Karu.Data.Sqlite;

public sealed class SqliteJournalSql : IJournalSql
{
    public string Create =>
        "CREATE TABLE IF NOT EXISTS \"karu_migrations\" (\n" +
        "  \"name\" TEXT PRIMARY KEY,\n" +
        "  \"checksum\" TEXT NOT NULL,\n" +
        "  \"applied_at\" TEXT NOT NULL\n" +
        ");";

    public string SelectApplied =>
        "SELECT \"name\" AS Name, \"checksum\" AS Checksum, \"applied_at\" AS AppliedAt FROM \"karu_migrations\" ORDER BY \"name\";";

    public string Insert =>
        "INSERT INTO \"karu_migrations\" (\"name\", \"checksum\", \"applied_at\") VALUES (@name, @checksum, @appliedAt);";
}
