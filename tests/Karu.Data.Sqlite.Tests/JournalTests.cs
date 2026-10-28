using Dapper;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class JournalTests
{
    [Fact]
    public void Create_insert_and_select_run_on_a_temp_database()
    {
        using var db = new TempDb();
        var j = db.Provider.Journal;
        using var c = db.Open();
        Exec(c, j.Create);
        Exec(c, j.Create); // idempotent
        c.Execute(j.Insert, new { name = "0001_create_product.sql", checksum = "abc", appliedAt = "2026-10-28 08:05:00.000" });
        var rows = c.Query(j.SelectApplied).ToList();
        var row = Assert.Single(rows);
        Assert.Equal("0001_create_product.sql", (string)row.Name);
        Assert.Equal("abc", (string)row.Checksum);
        Assert.Equal("2026-10-28 08:05:00.000", (string)row.AppliedAt);
    }

    [Fact]
    public void Name_is_the_primary_key()
    {
        using var db = new TempDb();
        var j = db.Provider.Journal;
        using var c = db.Open();
        Exec(c, j.Create);
        var args = new { name = "x", checksum = "c", appliedAt = "t" };
        c.Execute(j.Insert, args);
        Assert.ThrowsAny<System.Data.Common.DbException>(() => c.Execute(j.Insert, args));
    }
}
