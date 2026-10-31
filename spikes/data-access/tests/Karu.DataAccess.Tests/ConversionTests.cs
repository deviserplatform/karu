using Dapper;
using Karu.DataAccess;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace Karu.DataAccess.Tests;

/// <summary>Q4: untyped Dapper rows -> CLR values by metamodel field type, and how SQLite really stores things.</summary>
public class ConversionTests(ITestOutputHelper output)
{
    [Fact]
    public void Every_field_type_converts_to_the_expected_clr_type()
    {
        using var conn = Db.Open();
        var r = Db.Engine().Execute(conn, new QueryRequest(Db.Q("OrderReview"), Db.User(),
            new Dictionary<string, object?> { ["minTotal"] = "0" },
            UserFilters: [new Compare("number", "eq", "SO-0005")]));
        var row = Assert.Single(r.Rows);

        Assert.Equal(5L, Assert.IsType<long>(row["id"]));                                // Id
        Assert.Equal(4L, Assert.IsType<long>(row["customer"]));                          // Ref id
        Assert.Equal("O'Brien & Sons", Assert.IsType<string>(row["customer.name"]));     // String via join
        Assert.True(Assert.IsType<bool>(row["customer.vip"]));                           // Bool
        Assert.Equal("Submitted", Assert.IsType<string>(row["status"]));                 // Enum
        Assert.Equal(99.99m, Assert.IsType<decimal>(row["total"]));                      // Decimal
        Assert.Equal(new DateTime(2026, 10, 5, 16, 45, 0, 250, DateTimeKind.Utc), Assert.IsType<DateTime>(row["orderedAt"]));
        Assert.Equal(DateTimeKind.Utc, ((DateTime)row["orderedAt"]!).Kind);
        Assert.Equal(new DateOnly(2026, 10, 9), Assert.IsType<DateOnly>(row["deliveryDate"])); // Date
        Assert.Equal(2, Assert.IsType<int>(row["priority"]));                            // Int
        Assert.Equal("gift wrap", row["note"]);
    }

    [Fact]
    public void Nulls_come_back_as_null_for_every_type()
    {
        using var conn = Db.Open();
        var r = Db.Engine().Execute(conn, new QueryRequest(Db.Q("OrderReview"), Db.User(),
            new Dictionary<string, object?> { ["minTotal"] = "0" }, UserFilters: [new Compare("number", "eq", "SO-0003")]));
        var row = Assert.Single(r.Rows);
        Assert.Null(row["deliveryDate"]);
        Assert.Null(row["note"]);
    }

    [Fact]
    public void What_dapper_actually_hands_back_from_sqlite()
    {
        using var conn = Db.Open();
        var raw = (IDictionary<string, object?>)conn.Query(
            "SELECT total, price_whole, ordered_at, delivery_date, priority, vip, typeof(total) AS t1, typeof(price_whole) AS t2 FROM " +
            "(SELECT o.total, 150.00 AS price_whole, o.ordered_at, o.delivery_date, o.priority, c.vip FROM orders o JOIN customers c ON c.id=o.customer_id WHERE o.id=5)").Single();
        foreach (var (k, v) in raw) output.WriteLine($"{k} = {v} ({v?.GetType().Name ?? "null"})");

        Assert.IsType<double>(raw["total"]);         // 99.99 -> REAL
        Assert.Equal("real", raw["t1"]);
        Assert.IsType<string>(raw["ordered_at"]);    // no date type in SQLite
        Assert.IsType<string>(raw["delivery_date"]);
        Assert.IsType<long>(raw["priority"]);        // all integers are Int64
        Assert.IsType<long>(raw["vip"]);             // bools are 0/1 Int64
        // NUMERIC affinity stores 150.00 as INTEGER 150 (lossless), so the same column yields long or double.
        Assert.Equal("integer", conn.ExecuteScalar<string>("SELECT typeof(total) FROM orders WHERE id = 1"));
        Assert.IsType<long>(((IDictionary<string, object?>)conn.Query("SELECT total FROM orders WHERE id = 1").Single())["total"]);
    }

    [Fact]
    public void Decimal_storage_pitfalls_on_sqlite()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        conn.Execute("CREATE TABLE t (as_text TEXT, as_numeric NUMERIC, as_cents INTEGER)");
        foreach (var v in new[] { 9.99m, 100.00m, 0.10m, 0.20m, 12345678901234.56m, 1234567890123456.78m })
            conn.Execute("INSERT INTO t VALUES (@v, @v, @c)", new { v, c = (long)(v * 100) });

        // 1. Microsoft.Data.Sqlite binds System.Decimal as TEXT. In a TEXT column, comparisons become lexicographic:
        var textGt = conn.ExecuteScalar<long>("SELECT COUNT(*) FROM t WHERE as_text > @x", new { x = 50m });
        output.WriteLine($"TEXT column, as_text > 50 -> {textGt} rows (correct answer: 3)");
        Assert.NotEqual(3, textGt);   // '9.99' > '50' lexicographically

        // 2. NUMERIC column + decimal parameter: works, because the column's affinity converts the TEXT parameter.
        Assert.Equal(3, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM t WHERE as_numeric > @x", new { x = 50m }));

        // 3. ...but against an expression (no affinity), a TEXT-bound decimal never compares numerically:
        //    numbers always sort before TEXT, so SUM(..) >= '50' is false whatever the sum.
        var havingDecimal = conn.ExecuteScalar<long>("SELECT COUNT(*) FROM (SELECT SUM(as_numeric) s FROM t) WHERE s >= @x", new { x = 50m });
        var havingDouble = conn.ExecuteScalar<long>("SELECT COUNT(*) FROM (SELECT SUM(as_numeric) s FROM t) WHERE s >= @x", new { x = 50d });
        output.WriteLine($"SUM(..) >= @x: decimal param -> {havingDecimal}, double param -> {havingDouble}");
        Assert.Equal(0, havingDecimal);
        Assert.Equal(1, havingDouble);

        // 4. REAL arithmetic is binary floating point: 0.10 + 0.20 != 0.30 in SQL; exact in integer cents.
        Assert.Equal(0, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM t WHERE (SELECT SUM(as_numeric) FROM t WHERE as_cents IN (10, 20)) = 0.3"));
        Assert.Equal(30, conn.ExecuteScalar<long>("SELECT SUM(as_cents) FROM t WHERE as_cents IN (10, 20)"));

        // 5. More than ~15 significant digits do not survive REAL storage; TEXT and INTEGER cents do.
        var big = (IDictionary<string, object?>)conn.Query("SELECT as_text, as_numeric, as_cents FROM t WHERE as_cents = 123456789012345678").Single();
        output.WriteLine($"1234567890123456.78 -> text '{big["as_text"]}', numeric {big["as_numeric"]} ({big["as_numeric"]!.GetType().Name}), cents {big["as_cents"]}");
        Assert.Equal("1234567890123456.78", big["as_text"]);
        Assert.NotEqual(1234567890123456.78m, SqliteValueConverter.FromDb(FieldType.Decimal, big["as_numeric"], "big"));
        Assert.Equal(123456789012345678L, big["as_cents"]);

        // 6. Up to 14 integer digits + 2 decimals round-trips through REAL, but only if double -> decimal goes via
        //    the round-trip string: the (decimal)double cast keeps just 15 significant digits.
        Assert.Equal(12345678901234.6m, (decimal)12345678901234.56d);
        var ok = conn.ExecuteScalar<object>("SELECT as_numeric FROM t WHERE as_cents = 1234567890123456");
        Assert.Equal(12345678901234.56m, SqliteValueConverter.FromDb(FieldType.Decimal, ok, "ok"));
    }

    [Fact]
    public void Date_text_comparison_pitfalls_on_sqlite()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        // What Microsoft.Data.Sqlite writes for each CLR type when given unconverted (raw ADO.NET, no Dapper
        // type handlers involved, so global Dapper state cannot affect this probe):
        var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT @dt AS dt, @dtUtc AS dtUtc, @dto AS dto, @d AS d, @b AS b, @g AS g, typeof(@g) AS gt, @m AS m, typeof(@m) AS mt";
        cmd.Parameters.AddWithValue("@dt", new DateTime(2026, 10, 5, 16, 45, 0, 250));
        cmd.Parameters.AddWithValue("@dtUtc", new DateTime(2026, 10, 5, 16, 45, 0, DateTimeKind.Utc));
        cmd.Parameters.AddWithValue("@dto", new DateTimeOffset(2026, 10, 5, 16, 45, 0, TimeSpan.FromHours(1)));
        cmd.Parameters.AddWithValue("@d", new DateOnly(2026, 10, 5));
        cmd.Parameters.AddWithValue("@b", true);
        cmd.Parameters.AddWithValue("@g", Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301"));
        cmd.Parameters.AddWithValue("@m", 19.99m);
        var bound = new Dictionary<string, object?>();
        using (var rd = cmd.ExecuteReader())
        {
            rd.Read();
            for (var i = 0; i < rd.FieldCount; i++) bound[rd.GetName(i)] = rd.GetValue(i);
        }
        foreach (var (k, v) in bound) output.WriteLine($"{k} = {v} ({v?.GetType().Name})");
        Assert.Equal("2026-10-05 16:45:00.25", bound["dt"]);         // 'F' format: trailing zeros dropped, variable width
        Assert.Equal("2026-10-05 16:45:00", bound["dtUtc"]);         // Kind is silently lost
        Assert.Equal("2026-10-05 16:45:00+01:00", bound["dto"]);     // offset kept: text order != instant order
        Assert.Equal("2026-10-05", bound["d"]);
        Assert.Equal(1L, bound["b"]);
        Assert.Equal("text", bound["mt"]);                           // decimal -> TEXT
        Assert.Equal("text", bound["gt"]);                           // Guid -> TEXT, upper-case
        Assert.Equal("3F2504E0-4F89-11D3-9A0C-0305E82C3301", bound["g"]);

        // Mixed 'T' and ' ' separators break text ordering of the same instant.
        Assert.Equal(1L, conn.ExecuteScalar<long>("SELECT '2026-10-05T09:00:00' > '2026-10-05 23:00:00'"));
        // SQLite's own datetime() output has no fraction, so equality with '.000' fails.
        Assert.Equal(0L, conn.ExecuteScalar<long>("SELECT datetime('2026-10-05 09:00:00') = '2026-10-05 09:00:00.000'"));
        // The converter's fixed-width UTC format sorts correctly.
        var a = (string)SqliteValueConverter.ToDb(new FieldDef("x", FieldType.DateTime, "x"), "2026-10-05T10:00:00+01:00");
        var b = (string)SqliteValueConverter.ToDb(new FieldDef("x", FieldType.DateTime, "x"), "2026-10-05T09:30:00Z");
        Assert.Equal("2026-10-05 09:00:00.000", a);
        Assert.True(string.CompareOrdinal(a, b) < 0);
    }

    [Fact]
    public void Corrupt_storage_value_fails_loudly_with_field_name()
    {
        using var conn = Db.Open();
        conn.Execute("PRAGMA ignore_check_constraints = ON; UPDATE orders SET status = 'Shipped', delivery_date = '05/10/2026' WHERE id = 1;");
        var ex = Assert.Throws<RowConversionException>(() => Db.Engine().Execute(conn,
            new QueryRequest(Db.Q("OrderReview") with { Where = null }, Db.User(), new Dictionary<string, object?>())));
        output.WriteLine(ex.Message);
        Assert.Contains("status", ex.Message);
    }
}
