using Dapper;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Port of the SQLite JournalTests: the karu_migrations SQL runs on a fresh schema.</summary>
public class JournalTests
{
    [PostgresFact]
    public void Create_insert_and_select_run_on_a_fresh_schema()
    {
        using var schema = new PgSchema();
        var j = schema.Provider.Journal;
        using var c = schema.Open();
        Exec(c, j.Create);
        Exec(c, j.Create); // idempotent
        c.Execute(j.Insert, new { name = "0001_create_product.sql", checksum = "abc", appliedAt = "2026-10-28T08:05:00Z" });
        var rows = c.Query(j.SelectApplied).ToList();
        var row = Assert.Single(rows);
        Assert.Equal("0001_create_product.sql", (string)row.name);
        Assert.Equal("abc", (string)row.checksum);
        Assert.Equal("2026-10-28T08:05:00Z", (string)row.appliedat);
        var typed = Assert.Single(c.Query<Karu.Data.Migrations.AppliedMigration>(j.SelectApplied));
        Assert.Equal("0001_create_product.sql", typed.Name);
        Assert.Equal("abc", typed.Checksum);
        Assert.Equal("2026-10-28T08:05:00Z", typed.AppliedAt);
    }

    [PostgresFact]
    public void Name_is_the_primary_key()
    {
        using var schema = new PgSchema();
        var j = schema.Provider.Journal;
        using var c = schema.Open();
        Exec(c, j.Create);
        var args = new { name = "x", checksum = "c", appliedAt = "t" };
        c.Execute(j.Insert, args);
        Assert.ThrowsAny<System.Data.Common.DbException>(() => c.Execute(j.Insert, args));
    }
}
