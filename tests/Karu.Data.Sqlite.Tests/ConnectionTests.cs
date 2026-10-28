using Karu.Data.Schema;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class ConnectionTests
{
    [Fact]
    public void File_opens_for_writing_from_a_second_connection_right_after_a_unit_of_work()
    {
        using var db = new TempDb();
        using (var c = db.Open())
        {
            Exec(c, "CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)");
            using var tx = c.BeginTransaction();
            Exec(c, "INSERT INTO t (v) VALUES ('a')");
            tx.Commit();
        }

        using var second = db.Open();
        using var tx2 = second.BeginTransaction();
        Exec(second, "INSERT INTO t (v) VALUES ('b')");
        tx2.Commit();
        Assert.Equal(2L, Scalar(second, "SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public void Foreign_keys_are_on()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Assert.Equal(1L, Scalar(c, "PRAGMA foreign_keys"));
    }

    [Fact]
    public void Each_call_returns_a_new_connection()
    {
        using var db = new TempDb();
        using var a = db.Open();
        using var b = db.Open();
        Assert.NotSame(a, b);
    }

    [Fact]
    public void RegisterTypeHandlers_is_idempotent_and_round_trips_guid_and_utc_datetime()
    {
        using var db = new TempDb();
        db.Provider.RegisterTypeHandlers();
        db.Provider.RegisterTypeHandlers();
        using var c = db.Open();
        Exec(c, "CREATE TABLE a (id INTEGER PRIMARY KEY, g TEXT NOT NULL, at TEXT NOT NULL)");
        var g = Guid.NewGuid();
        var at = new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc);
        // Dapper binds Guid and DateTime natively on write; the handlers govern reads into typed models.
        Dapper.SqlMapper.Execute(c, "INSERT INTO a (g, at) VALUES (@g, @at)",
            new { g = g.ToString("D"), at = at.ToString(SqliteValueConverter.DateTimeFormat, System.Globalization.CultureInfo.InvariantCulture) });
        var row = Dapper.SqlMapper.QuerySingle<Row>(c, "SELECT g AS G, at AS At FROM a");
        Assert.Equal(g, row.G);
        Assert.Equal(at, row.At);
        Assert.Equal(DateTimeKind.Utc, row.At.Kind);
    }

    private sealed class Row { public Guid G { get; set; } public DateTime At { get; set; } }
}
