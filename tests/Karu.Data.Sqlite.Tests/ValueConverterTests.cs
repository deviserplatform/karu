using Karu.Data.Dialect;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class ValueConverterTests
{
    private static readonly SqliteValueConverter Conv = new();

    [Fact]
    public void Reference_converts_like_id()
    {
        var f = new FieldDef("brand", FieldType.Ref, "brand_id", new Label("b", "Brand"),
            target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand"));
        Assert.Equal(7L, Conv.ToDb(f, 7));
        Assert.Equal(7L, Conv.ToDb(f, 7L));
        Assert.Equal(7L, Conv.FromDb(f, 7L));
        Assert.Null(Conv.FromDb(f, null));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, "7"));
    }

    [Fact]
    public void DeletedAt_uses_the_datetime_rule()
    {
        var f = FieldDef.PlatformDeletedAt;
        Assert.Equal("2026-10-28 08:05:00.000", Conv.ToDb(f, new DateTimeOffset(2026, 10, 28, 9, 5, 0, TimeSpan.FromHours(1))));
        Assert.Equal(new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc), Conv.FromDb(f, "2026-10-28 08:05:00.000"));
        Assert.Null(Conv.ToDb(f, null));
    }

    [Fact]
    public void Large_price_round_trips_through_a_real_column()
    {
        var f = Field("price", FieldType.Decimal, precision: 15, scale: 2);
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE p (id INTEGER PRIMARY KEY, price REAL NOT NULL)");
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO p (price) VALUES ($v)";
            var p = cmd.CreateParameter();
            p.ParameterName = "$v";
            p.Value = Conv.ToDb(f, 1234567890123.45m);
            Assert.IsType<double>(p.Value);
            cmd.Parameters.Add(p);
            cmd.ExecuteNonQuery();
        }
        var stored = Scalar(c, "SELECT price FROM p");
        Assert.Equal(1234567890123.45m, Conv.FromDb(f, stored));
    }

    [Fact]
    public void Integer_150_reads_as_150_00()
    {
        var f = Field("price", FieldType.Decimal);
        var v = Assert.IsType<decimal>(Conv.FromDb(f, 150L));
        Assert.Equal(150.00m, v);
        Assert.Equal(2, v.Scale);
    }

    [Fact]
    public void Price_sort_is_numeric()
    {
        var f = Field("price", FieldType.Decimal);
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE p (id INTEGER PRIMARY KEY, price REAL NOT NULL)");
        foreach (var price in new[] { 129.00m, 9.99m, 50.00m })
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO p (price) VALUES ($v)";
            var p = cmd.CreateParameter();
            p.ParameterName = "$v";
            p.Value = Conv.ToDb(f, price);
            cmd.Parameters.Add(p);
            cmd.ExecuteNonQuery();
        }
        var list = new List<decimal>();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT price FROM p ORDER BY price";
        using var r = q.ExecuteReader();
        while (r.Read()) list.Add((decimal)Conv.FromDb(f, r.GetValue(0))!);
        Assert.Equal([9.99m, 50.00m, 129.00m], list);
    }

    [Theory]
    [InlineData("1.234")]       // beyond scale
    [InlineData("10000000000")] // beyond precision 12 / scale 2 (11 integer digits)
    [InlineData("-10000000000.00")]
    public void Values_beyond_precision_or_scale_are_rejected_not_rounded(string text)
    {
        var f = Field("price", FieldType.Decimal, precision: 12, scale: 2);
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Values_within_precision_and_scale_are_accepted()
    {
        var f = Field("price", FieldType.Decimal, precision: 12, scale: 2);
        Assert.Equal(9999999999.99, Conv.ToDb(f, 9999999999.99m));
        Assert.Equal(1.5, Conv.ToDb(f, 1.500m));
    }

    [Fact]
    public void Datetime_is_stored_as_fixed_width_utc_text()
    {
        var f = Field("at", FieldType.DateTime);
        var v = new DateTimeOffset(2026, 10, 28, 9, 5, 0, TimeSpan.FromHours(1));
        Assert.Equal("2026-10-28 08:05:00.000", Conv.ToDb(f, v));
        var back = Assert.IsType<DateTime>(Conv.FromDb(f, "2026-10-28 08:05:00.000"));
        Assert.Equal(DateTimeKind.Utc, back.Kind);
        Assert.Equal(v.UtcDateTime, back);
    }

    [Fact]
    public void Other_types_round_trip()
    {
        Assert.Equal(1L, Conv.ToDb(Field("b", FieldType.Bool), true));
        Assert.Equal(true, Conv.FromDb(Field("b", FieldType.Bool), 1L));
        Assert.Equal("2026-10-28", Conv.ToDb(Field("d", FieldType.Date), new DateOnly(2026, 10, 28)));
        Assert.Equal(new DateOnly(2026, 10, 28), Conv.FromDb(Field("d", FieldType.Date), "2026-10-28"));
        Assert.Equal(12, Conv.FromDb(Field("n", FieldType.Int), 12L));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(Field("n", FieldType.Int), long.MaxValue));
        Assert.Null(Conv.ToDb(Field("n", FieldType.Int), null));
    }
}
