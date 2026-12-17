using System.Data.Common;
using System.Globalization;
using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.SqlServer;

/// <summary>Platform inserts, the user upsert and the initialization lock on SQL Server (design D13).</summary>
public sealed class SqlServerPlatformSql(PlatformNames? names = null) : IPlatformSql
{
    private const string ReturningId = " RETURNING id";

    /// <summary>How long <see cref="InitializationLock"/> waits for another process to finish initializing, in milliseconds.</summary>
    internal const int InitializationLockTimeoutMs = 120_000;

    public PlatformNames Names { get; } = names ?? PlatformNames.Default;

    /// <summary>The shared insert (which validates the table and the columns) with its <c>RETURNING id</c> replaced by
    /// <c>OUTPUT INSERTED.id INTO @k</c> and a final <c>SELECT</c>, so it also works on a table with triggers.</summary>
    public CompiledSql Insert(PlatformInsert insert)
    {
        var shared = PlatformSqlBuilder.Insert(insert, Names);
        var sql = shared.Sql;
        var values = sql.IndexOf(") VALUES (", StringComparison.Ordinal);
        if (values < 0 || !sql.EndsWith(ReturningId, StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected shared platform insert text.");
        var head = sql[..(values + 1)];
        var tail = sql[(values + 1)..^ReturningId.Length];
        return new CompiledSql($"DECLARE @k TABLE (\"id\" bigint); {head} OUTPUT INSERTED.\"id\" INTO @k{tail}; SELECT \"id\" FROM @k;", shared.Parameters);
    }

    /// <summary>Update by subject, insert only when nothing matched. <c>UPDLOCK, SERIALIZABLE</c> takes a key-range lock on the
    /// unique <c>subject</c> index, so two first sign-ins of one subject run one after the other and the second one updates.</summary>
    public CompiledSql UpsertUser(string subject, string displayName, string? email, DateTime utcNow)
    {
        var user = Names.Quoted(PlatformTable.User);
        return new CompiledSql(
            $"DECLARE @k TABLE (id bigint); UPDATE {user} WITH (UPDLOCK, SERIALIZABLE) SET display_name = @displayName, email = @email, last_seen_at = @now " +
            "OUTPUT INSERTED.id INTO @k WHERE subject = @subject; " +
            $"IF NOT EXISTS (SELECT 1 FROM @k) INSERT INTO {user} (subject, display_name, email, first_seen_at, last_seen_at) OUTPUT INSERTED.id INTO @k " +
            "VALUES (@subject, @displayName, @email, @now, @now); SELECT id FROM @k;",
            new Dictionary<string, object?> { ["subject"] = subject, ["displayName"] = displayName, ["email"] = email, ["now"] = ((IPlatformSql)this).Timestamp(utcNow) });
    }

    public string GeneratedIdExpression => "OUTPUT INSERTED.id";

    /// <summary>Takes <c>karu_platform_init</c> for the transaction; the result is the return code of <c>sp_getapplock</c>
    /// (0 or 1 granted, below 0 refused).</summary>
    public string InitializationLock =>
        "DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'" + SqlServerPlatformMigrationProvider.InitializationResource + "', @LockMode = N'Exclusive', " +
        "@LockOwner = N'Transaction', @LockTimeout = " + InitializationLockTimeoutMs.ToString(CultureInfo.InvariantCulture) + "; SELECT @r;";
}

/// <summary>The platform script of SQL Server (one version-7 script, design D13), its journal and the initialization transaction.</summary>
public sealed class SqlServerPlatformMigrationProvider(IConnectionFactory connections, PlatformNames? names = null) : IPlatformMigrationProvider
{
    /// <summary>The placeholder the script writes before every table name.</summary>
    internal const string SchemaPlaceholder = "$(karu_schema).";

    /// <summary>The application lock that serializes platform initialization.</summary>
    internal const string InitializationResource = "karu_platform_init";

    internal PlatformNames Names { get; } = names ?? PlatformNames.Default;

    public IReadOnlyList<PlatformScript> Scripts { get; } = [new(7, "0007_platform.sql", Resource("0007_platform.sql"))];

    public IMigrationSessionSql? Session { get; } = new SqlServerMigrationSessionSql();

    public string CreateJournal
    {
        get
        {
            var journal = Names.Quoted(PlatformNames.PlatformJournal);
            var probe = Names.Schema is { } schema
                ? Literal(Bracketed(schema) + "." + Bracketed(PlatformNames.PlatformJournal))
                : null;
            var exists = probe is null
                ? $"OBJECT_ID(QUOTENAME(SCHEMA_NAME()) + N'.{Literal(Bracketed(PlatformNames.PlatformJournal))}', N'U')"
                : $"OBJECT_ID(N'{probe}', N'U')";
            return $"IF {exists} IS NULL CREATE TABLE {journal} (\n" +
                "  \"version\" int NOT NULL CONSTRAINT \"pk_karu_platform_migrations\" PRIMARY KEY,\n" +
                "  \"name\" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL,\n" +
                "  \"checksum\" nvarchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,\n" +
                "  \"applied_at\" datetimeoffset(3) NOT NULL CONSTRAINT \"df_karu_platform_migrations_applied_at\" DEFAULT SYSDATETIMEOFFSET()\n" +
                ");";
        }
    }

    public string ReadJournal =>
        $"SELECT \"version\" AS version, \"name\" AS name, \"checksum\" AS checksum FROM {Names.Quoted(PlatformNames.PlatformJournal)} ORDER BY \"version\";";

    public string InsertJournal =>
        $"INSERT INTO {Names.Quoted(PlatformNames.PlatformJournal)} (\"version\", \"name\", \"checksum\") VALUES (@version, @name, @checksum);";

    public DbConnection OpenConnection() => connections.Open();

    /// <summary>A transaction that holds <c>karu_platform_init</c> until it ends and in which a missing platform schema exists.
    /// A lock that is not granted in time (<c>sp_getapplock</c> below 0) rolls back and throws <see cref="InvalidOperationException"/>.</summary>
    public DbTransaction BeginInitialization(DbConnection connection)
    {
        var transaction = connection.BeginTransaction();
        try
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandTimeout = SqlServerPlatformSql.InitializationLockTimeoutMs / 1000 + 30;
                command.CommandText = new SqlServerPlatformSql(Names).InitializationLock;
                var result = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (result < 0)
                    throw new InvalidOperationException("Platform initialization is held by another process (sp_getapplock returned " + result.ToString(CultureInfo.InvariantCulture) + ").");
            }
            if (Names.Schema is { } schema)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"IF SCHEMA_ID(N'{Literal(schema)}') IS NULL EXEC(N'CREATE SCHEMA {Literal(Quote(schema))}');";
                command.ExecuteNonQuery();
            }
            return transaction;
        }
        catch
        {
            try { transaction.Rollback(); } catch (Exception) when (connection.State != System.Data.ConnectionState.Open) { }
            transaction.Dispose();
            throw;
        }
    }

    /// <summary>Sets the platform schema: <c>$(karu_schema).</c> becomes <c>"&lt;schema&gt;".</c>, or nothing when no schema is set, so
    /// the names resolve to the connection's default schema. The runner has already taken the checksum of the unchanged text.</summary>
    public string Prepare(string sql) =>
        sql.Replace(SchemaPlaceholder, Names.Schema is { } schema ? Quote(schema) + "." : "", StringComparison.Ordinal);

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static string Bracketed(string name) => "[" + name.Replace("]", "]]") + "]";

    private static string Literal(string text) => text.Replace("'", "''");

    private static string Resource(string file)
    {
        using var stream = typeof(SqlServerPlatformMigrationProvider).Assembly.GetManifestResourceStream("Karu.Data.SqlServer.migrations.sqlserver." + file)
            ?? throw new InvalidOperationException($"Missing embedded SQL Server platform migration '{file}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
