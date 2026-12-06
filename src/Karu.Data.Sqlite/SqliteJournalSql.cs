using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.Sqlite;

public sealed class SqliteJournalSql : IJournalSql
{
    public string Create =>
        $"CREATE TABLE IF NOT EXISTS \"{PlatformNames.Journal}\" (\n" +
        "  \"name\" TEXT PRIMARY KEY,\n" +
        "  \"checksum\" TEXT NOT NULL,\n" +
        "  \"applied_at\" TEXT NOT NULL\n" +
        ");";

    public string SelectApplied =>
        $"SELECT \"name\" AS Name, \"checksum\" AS Checksum, \"applied_at\" AS AppliedAt FROM \"{PlatformNames.Journal}\" ORDER BY \"name\";";

    public string Insert =>
        $"INSERT INTO \"{PlatformNames.Journal}\" (\"name\", \"checksum\", \"applied_at\") VALUES (@name, @checksum, @appliedAt);";
}
