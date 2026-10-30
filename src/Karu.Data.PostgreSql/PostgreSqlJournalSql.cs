using Karu.Data.Dialect;

namespace Karu.Data.PostgreSql;

public sealed class PostgreSqlJournalSql : IJournalSql
{
    public string Create =>
        "CREATE TABLE IF NOT EXISTS \"karu_migrations\" (\n" +
        "  \"name\" text PRIMARY KEY,\n" +
        "  \"checksum\" text NOT NULL,\n" +
        "  \"applied_at\" text NOT NULL\n" +
        ");";

    public string SelectApplied =>
        "SELECT \"name\" AS Name, \"checksum\" AS Checksum, \"applied_at\" AS AppliedAt FROM \"karu_migrations\" ORDER BY \"name\";";

    public string Insert =>
        "INSERT INTO \"karu_migrations\" (\"name\", \"checksum\", \"applied_at\") VALUES (@name, @checksum, @appliedAt);";
}
