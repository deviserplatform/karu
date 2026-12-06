using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.PostgreSql;

public sealed class PostgreSqlJournalSql(PlatformNames? names = null) : IJournalSql
{
    private readonly PlatformNames _names = names ?? PlatformNames.Default;

    public string Create =>
        (_names.Schema is { } schema ? $"CREATE SCHEMA IF NOT EXISTS {PostgreSqlPlatformMigrationProvider.QuoteIdentifier(schema)};\n" : "") +
        $"CREATE TABLE IF NOT EXISTS {_names.Quoted(PlatformNames.Journal)} (\n" +
        "  \"name\" text PRIMARY KEY,\n" +
        "  \"checksum\" text NOT NULL,\n" +
        "  \"applied_at\" text NOT NULL\n" +
        ");";

    public string SelectApplied =>
        $"SELECT \"name\" AS Name, \"checksum\" AS Checksum, \"applied_at\" AS AppliedAt FROM {_names.Quoted(PlatformNames.Journal)} ORDER BY \"name\";";

    public string Insert =>
        $"INSERT INTO {_names.Quoted(PlatformNames.Journal)} (\"name\", \"checksum\", \"applied_at\") VALUES (@name, @checksum, @appliedAt);";
}
