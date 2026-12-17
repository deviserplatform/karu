using Dapper;
using Karu.Data.Migrations;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests.Migrations;

/// <summary>Design D15: the karu_migrations SQL runs on a fresh schema and creates a missing platform schema.</summary>
public class JournalTests
{
    [Fact]
    public void Create_text_for_the_default_and_a_declared_schema()
    {
        var plain = new SqlServerJournalSql().Create;
        Assert.StartsWith("IF OBJECT_ID(N'[karu_migrations]', N'U') IS NULL CREATE TABLE \"karu_migrations\" (", plain);
        Assert.DoesNotContain("SCHEMA", plain);
        var named = new SqlServerJournalSql(new Karu.Data.Platform.PlatformNames("a\"b']")).Create;
        Assert.StartsWith("IF SCHEMA_ID(N'a\"b'']') IS NULL EXEC(N'CREATE SCHEMA \"a\"\"b'']\"');\n", named);
        Assert.Contains("OBJECT_ID(N'[a\"b'']]].[karu_migrations]', N'U') IS NULL CREATE TABLE \"a\"\"b']\".\"karu_migrations\"", named);
    }

    [DbFact]
    public void Create_insert_and_select_run_on_a_fresh_schema()
    {
        using var db = new TestDb();
        var j = db.Provider.Journal;
        using var c = db.Open();
        Exec(c, j.Create);
        Exec(c, j.Create); // idempotent
        c.Execute(j.Insert, new { name = "0001_create_product.sql", checksum = "abc", appliedAt = "2026-10-28T08:05:00Z" });
        var typed = Assert.Single(c.Query<AppliedMigration>(j.SelectApplied));
        Assert.Equal("0001_create_product.sql", typed.Name);
        Assert.Equal("abc", typed.Checksum);
        Assert.Equal("2026-10-28T08:05:00Z", typed.AppliedAt);
    }

    [DbFact]
    public void Name_is_the_primary_key_and_rows_come_back_in_binary_name_order()
    {
        using var db = new TestDb();
        var j = db.Provider.Journal;
        using var c = db.Open();
        Exec(c, j.Create);
        foreach (var name in new[] { "0002_b.sql", "0001_a.sql", "0010_c.sql" })
            c.Execute(j.Insert, new { name, checksum = "c", appliedAt = "t" });
        Assert.Equal(["0001_a.sql", "0002_b.sql", "0010_c.sql"], c.Query<AppliedMigration>(j.SelectApplied).Select(a => a.Name));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => c.Execute(j.Insert, new { name = "0001_a.sql", checksum = "c", appliedAt = "t" }));
    }

    [DbFact]
    public void A_missing_platform_schema_is_created_and_the_journal_goes_into_it()
    {
        using var db = new TestDb();
        var schema = "j_" + Guid.NewGuid().ToString("N");
        try
        {
            var provider = db.NewProvider(schema);
            var j = provider.Journal;
            using var c = provider.Connections.Open();
            Exec(c, j.Create);
            Exec(c, j.Create); // the schema and the table exist now
            c.Execute(j.Insert, new { name = "0001_x.sql", checksum = "abc", appliedAt = "t" });
            Assert.Equal("0001_x.sql", Assert.Single(c.Query<AppliedMigration>(j.SelectApplied)).Name);
            Assert.Equal(1, Convert.ToInt32(Scalar(c, $"SELECT COUNT(*) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'{schema}' AND t.name = N'karu_migrations'")));
            Assert.Equal(0, Convert.ToInt32(Scalar(c, "SELECT COUNT(*) FROM sys.tables WHERE name = N'karu_migrations' AND schema_id = SCHEMA_ID()")));
        }
        finally
        {
            TestDb.Admin(a =>
            {
                Exec(a, $"IF OBJECT_ID(N'[{schema}].[karu_migrations]', N'U') IS NOT NULL DROP TABLE [{schema}].[karu_migrations];");
                Exec(a, $"IF SCHEMA_ID(N'{schema}') IS NOT NULL DROP SCHEMA [{schema}];");
            });
        }
    }
}
