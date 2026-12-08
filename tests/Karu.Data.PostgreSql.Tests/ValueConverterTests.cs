using Karu.Data.Dialect;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Design D3 storage rules, checked without a server.</summary>
public class ValueConverterTests
{
    private static readonly PostgreSqlValueConverter Conv = new();

    private static FieldDef RefField() => new("brand", FieldType.Ref, "brand_id", new Label("b", "Brand"),
        target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand"));

    [Fact]
    public void Id_and_reference_bind_and_read_as_long()
    {
        foreach (var f in new[] { FieldDef.PlatformId, RefField() })
        {
            Assert.IsType<long>(Conv.ToDb(f, 7));
            Assert.Equal(7L, Conv.ToDb(f, 7L));
            Assert.Equal(7L, Conv.ToDb(f, "7"));
            Assert.Equal(7L, Conv.FromDb(f, 7L));
            Assert.Null(Conv.FromDb(f, null));
            Assert.Null(Conv.FromDb(f, DBNull.Value));
            Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, "7"));
        }
    }

    [Fact]
    public void Int_binds_as_checked_int_and_reads_from_int()
    {
        var f = Field("n", FieldType.Int);
        Assert.IsType<int>(Conv.ToDb(f, 12L));
        Assert.Equal(12, Conv.ToDb(f, 12));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, long.MaxValue));
        Assert.Equal(12, Assert.IsType<int>(Conv.FromDb(f, 12)));
        Assert.Equal(12, Conv.FromDb(f, 12L));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, long.MaxValue));
        Assert.Null(Conv.ToDb(f, null));
    }

    [Fact]
    public void Decimal_binds_as_decimal_and_reads_at_scale()
    {
        var f = Field("price", FieldType.Decimal, precision: 12, scale: 2);
        Assert.Equal(1.5m, Assert.IsType<decimal>(Conv.ToDb(f, 1.500m)));
        Assert.Equal(9999999999.99m, Conv.ToDb(f, 9999999999.99m));
        Assert.Equal(12m, Conv.ToDb(f, "12"));
        var v = Assert.IsType<decimal>(Conv.FromDb(f, 150m));
        Assert.Equal(150.00m, v);
        Assert.Equal(2, v.Scale);
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, 150.0));
    }

    [Fact]
    public void Decimal_of_precision_28_round_trips_exactly()
    {
        var f = Field("big", FieldType.Decimal, precision: 28, scale: 4);
        var value = 123456789012345678901234.5678m;
        Assert.Equal(value, Conv.ToDb(f, value));
        Assert.Equal("123456789012345678901234.5678",
            ((decimal)Conv.FromDb(f, value)!).ToString(System.Globalization.CultureInfo.InvariantCulture));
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
    public void Bool_binds_and_reads_as_bool()
    {
        var f = Field("b", FieldType.Bool);
        Assert.Equal(true, Conv.ToDb(f, true));
        Assert.Equal(false, Conv.ToDb(f, "false"));
        Assert.Equal(true, Conv.FromDb(f, true));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, 1));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, 1L));
    }

    [Fact]
    public void String_and_enum_are_text_and_enum_values_are_checked()
    {
        var s = Field("name", FieldType.String);
        var e = Field("status", FieldType.Enum, values: ["Draft", "Active"]);
        Assert.Equal("x'); DROP TABLE t; --", Conv.ToDb(s, "x'); DROP TABLE t; --"));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(s, 5));
        Assert.Equal("Active", Conv.ToDb(e, "Active"));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(e, "active"));
        Assert.Equal("Draft", Conv.FromDb(e, "Draft"));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(e, "Gone"));
    }

    [Fact]
    public void Date_binds_as_DateOnly_and_reads_from_DateOnly_or_DateTime()
    {
        var f = Field("d", FieldType.Date);
        var d = new DateOnly(2026, 10, 28);
        Assert.Equal(d, Assert.IsType<DateOnly>(Conv.ToDb(f, "2026-10-28")));
        Assert.Equal(d, Conv.ToDb(f, d));
        Assert.Equal(d, Conv.FromDb(f, d));
        Assert.Equal(d, Conv.FromDb(f, new DateTime(2026, 10, 28)));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, "28.10.2026"));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, "2026-10-28"));
    }

    [Fact]
    public void Datetime_binds_as_offset_zero_DateTimeOffset_and_reads_as_utc_DateTime()
    {
        foreach (var f in new[] { Field("at", FieldType.DateTime), FieldDef.PlatformDeletedAt })
        {
            var v = new DateTimeOffset(2026, 10, 28, 9, 5, 0, TimeSpan.FromHours(1));
            var bound = Assert.IsType<DateTimeOffset>(Conv.ToDb(f, v));
            Assert.Equal(TimeSpan.Zero, bound.Offset);
            Assert.Equal(new DateTimeOffset(2026, 10, 28, 8, 5, 0, TimeSpan.Zero), bound);
            Assert.Equal(TimeSpan.Zero, ((DateTimeOffset)Conv.ToDb(f, "2026-10-28T09:05:00+01:00")!).Offset);
            Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, new DateTime(2026, 10, 28, 8, 5, 0)));

            var utc = new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc);
            var back = Assert.IsType<DateTime>(Conv.FromDb(f, utc));
            Assert.Equal(DateTimeKind.Utc, back.Kind);
            Assert.Equal(utc, back);
            Assert.Equal(utc, Conv.FromDb(f, v));
            Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, new DateTime(2026, 10, 28, 8, 5, 0)));
            Assert.Null(Conv.ToDb(f, null));
        }
    }

    private static FieldDef Mapped(string? type, FieldType kind = FieldType.String, IReadOnlyList<string>? values = null) =>
        new("code", kind, "Code", new Label("code", "Code"), enumValues: values, physicalType: type, mapped: true);

    [Fact]
    public void A_fixed_length_string_is_read_without_trailing_spaces_only()
    {
        var f = Mapped("char(8)");
        Assert.Equal("ALFKI", Conv.FromDb(f, "ALFKI   "));
        Assert.Equal(" AL FKI", Conv.FromDb(f, " AL FKI  "));
        Assert.Equal("AL\t", Conv.FromDb(f, "AL\t  "));
        Assert.Equal("", Conv.FromDb(f, "        "));
        Assert.Null(Conv.FromDb(f, null));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, 5));
    }

    [Fact]
    public void Other_strings_keep_their_spaces()
    {
        foreach (var type in new string?[] { "varchar(8)", "character varying(8)", "char", "bpchar", "text", null })
            Assert.Equal("ALFKI   ", Conv.FromDb(Mapped(type), "ALFKI   "));
        Assert.Equal("ALFKI   ", Conv.FromDb(Field("code", FieldType.String), "ALFKI   "));
    }

    [Fact]
    public void Enum_values_are_not_trimmed_and_writes_are_unchanged()
    {
        var e = Mapped("char(8)", FieldType.Enum, ["Draft", "Draft  "]);
        Assert.Equal("Draft  ", Conv.FromDb(e, "Draft  "));
        var f = Mapped("char(8)");
        Assert.Equal("ALFKI  ", Conv.ToDb(f, "ALFKI  "));
        Assert.Equal("ALFKI  ", Conv.ToQueryParameter(f, "ALFKI  "));
    }

    [PostgresFact]
    public void A_managed_entity_keeps_trailing_spaces_on_PostgreSQL()
    {
        using var schema = new PgSchema();
        var model = TestSupport.Catalogue();
        var brand = model.FindEntity("Catalogue.Brand")!;
        using (var c = schema.Open())
            QueryAndWriteTests.CreateTables(schema.Provider, c, brand, model.FindEntity("Catalogue.Category")!, model.FindEntity("Catalogue.Product")!);
        var service = new Karu.Data.Records.RecordService(schema.Provider, model);
        var created = service.Create(brand, System.Text.Json.JsonSerializer.SerializeToElement(new { name = "Lumen  " }));
        Assert.True(created.IsValid);
        var read = service.Get(brand, Convert.ToInt64(created.Record!["id"]));
        Assert.Equal("Lumen  ", read!["name"]);
    }
}
