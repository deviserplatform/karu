using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Server-free text of the SQL Server platform statements (design D13).</summary>
public sealed class PlatformSqlTests
{
    [Fact]
    public void Insert_returns_the_id_through_an_output_table_and_binds_every_value()
    {
        using var provider = new SqlServerProvider(null);
        var insert = provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.User, new Dictionary<string, object?> { ["subject"] = "dev:O'Reilly", ["display_name"] = "x" }));
        Assert.Equal(
            "DECLARE @k TABLE (\"id\" bigint); INSERT INTO \"karu_user\" (\"subject\", \"display_name\") OUTPUT INSERTED.\"id\" INTO @k VALUES (@p0, @p1); SELECT \"id\" FROM @k;",
            insert.Sql);
        Assert.DoesNotContain("O'Reilly", insert.Sql);
        Assert.Equal("dev:O'Reilly", insert.Parameters["p0"]);
        Assert.Equal("x", insert.Parameters["p1"]);
        Assert.Equal("OUTPUT INSERTED.id", provider.PlatformSql.GeneratedIdExpression);
    }

    [Fact]
    public void Insert_is_qualified_with_the_platform_schema_and_keeps_the_shared_refusals()
    {
        using var provider = new SqlServerProvider(null, "karu");
        var insert = provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.JobRun, new Dictionary<string, object?> { ["job_name"] = "J" }));
        Assert.Equal(
            "DECLARE @k TABLE (\"id\" bigint); INSERT INTO \"karu\".\"karu_job_run\" (\"job_name\") OUTPUT INSERTED.\"id\" INTO @k VALUES (@p0); SELECT \"id\" FROM @k;",
            insert.Sql);
        Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert((PlatformTable)999, new Dictionary<string, object?> { ["subject"] = "x" })));
        Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.User, new Dictionary<string, object?> { ["qualified_name"] = "x" })));
        Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.User, new Dictionary<string, object?>())));
    }

    [Fact]
    public void The_user_upsert_updates_by_subject_under_a_range_lock_and_inserts_only_when_nothing_matched()
    {
        using var provider = new SqlServerProvider(null);
        var at = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
        var upsert = provider.PlatformSql.UpsertUser("dev:ann", "Ann", null, at);
        Assert.Equal(
            "DECLARE @k TABLE (id bigint); UPDATE \"karu_user\" WITH (UPDLOCK, SERIALIZABLE) SET display_name = @displayName, email = @email, last_seen_at = @now OUTPUT INSERTED.id INTO @k WHERE subject = @subject; " +
            "IF NOT EXISTS (SELECT 1 FROM @k) INSERT INTO \"karu_user\" (subject, display_name, email, first_seen_at, last_seen_at) OUTPUT INSERTED.id INTO @k VALUES (@subject, @displayName, @email, @now, @now); SELECT id FROM @k;",
            upsert.Sql);
        Assert.Equal("dev:ann", upsert.Parameters["subject"]);
        Assert.Equal("Ann", upsert.Parameters["displayName"]);
        Assert.Null(upsert.Parameters["email"]);
        Assert.Equal(new DateTimeOffset(at), upsert.Parameters["now"]);
        Assert.Equal(4, upsert.Parameters.Count);

        using var named = new SqlServerProvider(null, "karu");
        Assert.Contains("UPDATE \"karu\".\"karu_user\" WITH (UPDLOCK, SERIALIZABLE)", named.PlatformSql.UpsertUser("s", "n", "e", at).Sql);
        Assert.Contains("INSERT INTO \"karu\".\"karu_user\" (subject,", named.PlatformSql.UpsertUser("s", "n", "e", at).Sql);
    }

    [Fact]
    public void The_initialization_lock_is_an_exclusive_transaction_owned_application_lock()
    {
        using var provider = new SqlServerProvider(null);
        Assert.Equal(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'karu_platform_init', @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 120000; SELECT @r;",
            provider.PlatformSql.InitializationLock);
    }

    [Fact]
    public void The_journal_statements_use_the_platform_names()
    {
        using var plain = new SqlServerProvider(null);
        var journal = plain.PlatformMigrations;
        Assert.StartsWith("IF OBJECT_ID(QUOTENAME(SCHEMA_NAME()) + N'.[karu_platform_migrations]', N'U') IS NULL CREATE TABLE \"karu_platform_migrations\" (", journal.CreateJournal);
        Assert.Contains("\"version\" int NOT NULL CONSTRAINT \"pk_karu_platform_migrations\" PRIMARY KEY", journal.CreateJournal);
        Assert.Contains("\"checksum\" nvarchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL", journal.CreateJournal);
        Assert.Equal("SELECT \"version\" AS version, \"name\" AS name, \"checksum\" AS checksum FROM \"karu_platform_migrations\" ORDER BY \"version\";", journal.ReadJournal);
        Assert.Equal("INSERT INTO \"karu_platform_migrations\" (\"version\", \"name\", \"checksum\") VALUES (@version, @name, @checksum);", journal.InsertJournal);

        using var named = new SqlServerProvider(null, "karu");
        Assert.StartsWith("IF OBJECT_ID(N'[karu].[karu_platform_migrations]', N'U') IS NULL CREATE TABLE \"karu\".\"karu_platform_migrations\" (", named.PlatformMigrations.CreateJournal);
        Assert.Contains("\"karu\".\"karu_platform_migrations\"", named.PlatformMigrations.ReadJournal);
        Assert.Contains("\"karu\".\"karu_platform_migrations\"", named.PlatformMigrations.InsertJournal);
    }

    [Fact]
    public void Prepare_sets_the_schema_or_removes_the_placeholder_and_the_script_has_only_the_placeholder()
    {
        using var plain = new SqlServerProvider(null);
        using var named = new SqlServerProvider(null, "a\"b");
        var script = Assert.Single(plain.PlatformMigrations.Scripts);
        Assert.Equal((7, "0007_platform.sql"), (script.Version, script.Name));
        var sql = script.Sql;
        Assert.Contains("CREATE TABLE $(karu_schema).karu_user (", sql);

        var without = plain.PlatformMigrations.Prepare(sql);
        Assert.DoesNotContain("$(karu_schema)", without);
        Assert.Contains("CREATE TABLE karu_user (", without);
        Assert.Contains("REFERENCES karu_entity_type(\"id\")", without);

        var with = named.PlatformMigrations.Prepare(sql);
        Assert.DoesNotContain("$(karu_schema)", with);
        Assert.Contains("CREATE TABLE \"a\"\"b\".karu_user (", with);
        Assert.Contains("REFERENCES \"a\"\"b\".karu_entity_type(\"id\")", with);
        Assert.Equal("plain text", plain.PlatformMigrations.Prepare("plain text"));

        // Every table of the script is written with the placeholder; none without it.
        foreach (var name in PlatformNames.All.Where(n => n != PlatformNames.Journal && n != PlatformNames.PlatformJournal))
            Assert.Contains($"CREATE TABLE $(karu_schema).{name} (", sql);
        Assert.Empty(System.Text.RegularExpressions.Regex.Matches(sql, @"(?<![\w.])karu_(?!schema)\w+"));
        // The script needs no GO: the session leaves it as one batch.
        Assert.Equal([sql], Assert.IsType<SqlServerMigrationSessionSql>(plain.PlatformMigrations.Session).Batches(sql));
    }
}
