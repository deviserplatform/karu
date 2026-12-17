using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.SqlServer;

/// <summary>The <c>karu_migrations</c> journal on SQL Server (design D13, D15): same columns and queries as the
/// PostgreSQL journal, with the text columns in the binary collation.</summary>
public sealed class SqlServerJournalSql(PlatformNames? names = null) : IJournalSql
{
    internal PlatformNames Names { get; } = names ?? PlatformNames.Default;

    public string Create
    {
        get
        {
            var table = Names.Quoted(PlatformNames.Journal);
            var schema = Names.Schema is { } s
                ? $"IF SCHEMA_ID(N'{Literal(s)}') IS NULL EXEC(N'CREATE SCHEMA {Literal(Quote(s))}');\n"
                : "";
            return schema +
                $"IF OBJECT_ID(N'{Literal(Bracketed())}', N'U') IS NULL CREATE TABLE {table} (\n" +
                "  \"name\" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT \"pk_karu_migrations\" PRIMARY KEY,\n" +
                "  \"checksum\" nvarchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,\n" +
                "  \"applied_at\" nvarchar(40) COLLATE Latin1_General_100_BIN2 NOT NULL\n" +
                ");";
        }
    }

    public string SelectApplied =>
        $"SELECT \"name\" AS Name, \"checksum\" AS Checksum, \"applied_at\" AS AppliedAt FROM {Names.Quoted(PlatformNames.Journal)} ORDER BY \"name\";";

    public string Insert =>
        $"INSERT INTO {Names.Quoted(PlatformNames.Journal)} (\"name\", \"checksum\", \"applied_at\") VALUES (@name, @checksum, @appliedAt);";

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static string Literal(string text) => text.Replace("'", "''");

    private string Bracketed()
    {
        static string B(string n) => "[" + n.Replace("]", "]]") + "]";
        return Names.Schema is { } s ? B(s) + "." + B(PlatformNames.Journal) : B(PlatformNames.Journal);
    }
}
