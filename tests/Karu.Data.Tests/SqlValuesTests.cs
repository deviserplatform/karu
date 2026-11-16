using System.Globalization;
using Karu.Data.Dialect;
using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;

namespace Karu.Data.Tests;

public class SqlValuesTests
{
    /// <summary>The date and datetime half of a provider's FromDb: SQLite text, PostgreSQL DateOnly/DateTime.</summary>
    private sealed class Converter : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => throw new NotSupportedException();

        public object? FromDb(FieldDef field, object? stored) => (field.Type, stored) switch
        {
            (FieldType.Date, string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            (FieldType.Date, DateOnly d) => d,
            (FieldType.DateTime, string s) => DateTime.SpecifyKind(
                DateTime.ParseExact(s, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), DateTimeKind.Utc),
            (FieldType.DateTime, DateTime { Kind: DateTimeKind.Utc } d) => d,
            _ => throw new ValueConversionException($"unexpected {stored}"),
        };
    }

    private static SqlColumnDef Col(string name, FieldType type, int scale = 2) =>
        new(name, new FieldDef(name, type, Naming.Column(name), Label.ForField("catalogue", "Report", name), precision: 12, scale: scale));

    private static object? Convert(FieldType type, object? raw, int scale = 2) =>
        SqlValues.Convert(Col("c", type, scale), raw, new Converter());

    [Fact]
    public void Null_stays_null_for_every_type()
    {
        foreach (var type in new[] { FieldType.String, FieldType.Int, FieldType.Decimal, FieldType.Bool, FieldType.Date, FieldType.DateTime })
        {
            Assert.Null(Convert(type, null));
            Assert.Null(Convert(type, DBNull.Value));
        }
    }

    [Theory]
    [InlineData(2L)]
    [InlineData(2)]
    [InlineData((short)2)]
    [InlineData(2.0)]
    public void Int_comes_from_any_whole_number(object raw) => Assert.Equal(2, Assert.IsType<int>(Convert(FieldType.Int, raw)));

    [Fact]
    public void Count_as_a_long_and_a_whole_numeric_become_int()
    {
        Assert.Equal(7, Convert(FieldType.Int, 7L));
        Assert.Equal(7, Convert(FieldType.Int, 7m)); // SUM(int) is numeric on PostgreSQL
        Assert.Equal(-3, Convert(FieldType.Int, -3.0m));
    }

    [Theory]
    [InlineData(2.5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Int_refuses_a_fraction_or_a_non_number(double raw) =>
        Assert.Throws<ValueConversionException>(() => Convert(FieldType.Int, raw));

    [Fact]
    public void Int_refuses_a_value_outside_the_int_range_naming_the_column()
    {
        var error = Assert.Throws<ValueConversionException>(() => SqlValues.Convert(Col("products", FieldType.Int), 3_000_000_000L, new Converter()));
        Assert.Contains("'products'", error.Message);
        Assert.Throws<ValueConversionException>(() => Convert(FieldType.Int, 3_000_000_000m));
        Assert.Throws<ValueConversionException>(() => Convert(FieldType.Int, ulong.MaxValue));
    }

    [Fact]
    public void Int_refuses_text()
    {
        var error = Assert.Throws<ValueConversionException>(() => SqlValues.Convert(Col("products", FieldType.Int), "many", new Converter()));
        Assert.Contains("'products'", error.Message);
        Assert.Contains("many", error.Message);
    }

    [Fact]
    public void Average_as_a_double_becomes_a_decimal_at_the_scale()
    {
        var value = Assert.IsType<decimal>(Convert(FieldType.Decimal, 150.01d));
        Assert.Equal(150.01m, value);
        Assert.Equal(2, value.Scale);
        Assert.Equal("150.01", value.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Decimal_keeps_trailing_zeros_to_the_scale()
    {
        Assert.Equal("150.00", Assert.IsType<decimal>(Convert(FieldType.Decimal, 150L)).ToString(CultureInfo.InvariantCulture));
        Assert.Equal("150.0", Assert.IsType<decimal>(Convert(FieldType.Decimal, 150d, 1)).ToString(CultureInfo.InvariantCulture));
        Assert.Equal("150", Assert.IsType<decimal>(Convert(FieldType.Decimal, 150m, 0)).ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_numeric_with_many_decimals_is_rounded_to_the_scale()
    {
        // PostgreSQL AVG(numeric) returns 16 decimals.
        var value = Assert.IsType<decimal>(Convert(FieldType.Decimal, 150.0100000000000000m));
        Assert.Equal("150.01", value.ToString(CultureInfo.InvariantCulture));
        Assert.Equal("33.33", Assert.IsType<decimal>(Convert(FieldType.Decimal, 100m / 3)).ToString(CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(0.125, "0.13")]
    [InlineData(2.675, "2.68")]
    [InlineData(-0.125, "-0.13")]
    [InlineData(0.005, "0.01")]
    public void The_midpoint_rounds_away_from_zero(double raw, string expected)
    {
        Assert.Equal(expected, ((decimal)Convert(FieldType.Decimal, raw)!).ToString(CultureInfo.InvariantCulture));
        Assert.Equal(expected, ((decimal)Convert(FieldType.Decimal, decimal.Parse(raw.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture))!).ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Decimal_refuses_text_and_a_non_finite_double()
    {
        Assert.Throws<ValueConversionException>(() => Convert(FieldType.Decimal, "1.5"));
        Assert.Throws<ValueConversionException>(() => Convert(FieldType.Decimal, double.NaN));
    }

    [Theory]
    [InlineData(0L, false)]
    [InlineData(1L, true)]
    [InlineData(0, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Bool_comes_from_a_bool_or_zero_and_one(object raw, bool expected) =>
        Assert.Equal(expected, Convert(FieldType.Bool, raw));

    [Theory]
    [InlineData(2L)]
    [InlineData("true")]
    [InlineData(1.0)]
    public void Bool_refuses_anything_else(object raw) => Assert.Throws<ValueConversionException>(() => Convert(FieldType.Bool, raw));

    [Fact]
    public void String_only_from_a_string()
    {
        Assert.Equal("Lumina", Convert(FieldType.String, "Lumina"));
        Assert.Equal("", Convert(FieldType.String, ""));
        Assert.Throws<ValueConversionException>(() => Convert(FieldType.String, 5L));
    }

    [Fact]
    public void Date_text_from_sqlite_and_a_date_only_from_postgresql_become_a_date_only()
    {
        Assert.Equal(new DateOnly(2026, 3, 1), Convert(FieldType.Date, "2026-03-01"));
        Assert.Equal(new DateOnly(2026, 3, 1), Convert(FieldType.Date, new DateOnly(2026, 3, 1)));
        Assert.Throws<ValueConversionException>(() => Convert(FieldType.Date, 20260301L));
    }

    [Fact]
    public void A_datetime_comes_out_as_utc()
    {
        var expected = new DateTime(2026, 3, 1, 8, 30, 0, DateTimeKind.Utc);
        var fromText = Assert.IsType<DateTime>(Convert(FieldType.DateTime, "2026-03-01 08:30:00.000"));
        Assert.Equal(expected, fromText);
        Assert.Equal(DateTimeKind.Utc, fromText.Kind);
        Assert.Equal(expected, Convert(FieldType.DateTime, expected));
    }

    [Fact]
    public void A_date_the_provider_cannot_read_names_the_column()
    {
        var error = Assert.Throws<ValueConversionException>(() => SqlValues.Convert(Col("day", FieldType.Date), "not a date", new Converter()));
        Assert.Contains("'day'", error.Message);
    }
}
