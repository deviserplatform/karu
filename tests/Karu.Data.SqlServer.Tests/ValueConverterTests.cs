using Dapper;
using Karu.Data.Dialect;
using Karu.Data.SqlServer;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Design D7 storage rules: checked without a server, then a round trip through a real table.</summary>
public class ValueConverterTests
{
    private static readonly SqlServerValueConverter Conv = new();

    private static FieldDef RefField() => new("brand", FieldType.Ref, "brand_id", new Label("b", "Brand"),
        target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand"));

    private static FieldDef UuidId(bool assigned = true) => FieldDef.ForDeclaredId(KeyType.Uuid, assigned, null);

    private static FieldDef StringId() => FieldDef.ForDeclaredId(KeyType.String, true, 20);

    private static FieldDef UuidRef() => new("shipper", FieldType.Ref, "shipper_id", new Label("s", "Shipper"),
        target: new ReferenceTarget("Logistics.Shipper", "logistics_shipper", KeyType: KeyType.Uuid));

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
    public void Uuid_keys_and_references_bind_as_Guid_and_read_as_lowercase_text()
    {
        const string text = "0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11";
        var guid = Guid.Parse(text);
        foreach (var f in new[] { UuidId(), UuidId(false), UuidRef() })
        {
            Assert.Equal(guid, Assert.IsType<Guid>(Conv.ToDb(f, text)));
            Assert.Equal(guid, Conv.ToDb(f, guid));
            Assert.Equal(text, Conv.FromDb(f, guid));
            Assert.Equal(text, Conv.FromDb(f, text.ToUpperInvariant()));
            Assert.Null(Conv.ToDb(f, null));
            Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, text.ToUpperInvariant())); // one key, one text
            Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, "not a uuid"));
            Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, 5));
            Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, 5L));
        }
    }

    [Fact]
    public void String_keys_bind_and_read_as_text_and_refuse_an_empty_key()
    {
        var f = StringId();
        Assert.Equal("NORTH", Conv.ToDb(f, "NORTH"));
        Assert.Equal("NORTH ", Conv.FromDb(f, "NORTH "));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, ""));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, 5L));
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
    public void Query_thresholds_keep_their_parsed_decimal_and_int64()
    {
        Assert.Equal(1.234m, Conv.ToQueryParameter(Field("price", FieldType.Decimal, precision: 12, scale: 2), 1.234m));
        Assert.Equal(5_000_000_000L, Conv.ToQueryParameter(Field("n", FieldType.Int), 5_000_000_000L));
        Assert.Equal(7, Conv.ToQueryParameter(Field("n", FieldType.Int), 7));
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
        Assert.Equal("Ärger 😀 ﬁ", Conv.ToDb(s, "Ärger 😀 ﬁ"));
        Assert.Equal("Lumen  ", Conv.FromDb(s, "Lumen  ")); // trailing spaces are kept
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
            Assert.Equal(DateTimeKind.Utc, ((DateTime)Conv.FromDb(f, v)!).Kind);
            Assert.Throws<ValueConversionException>(() => Conv.FromDb(f, new DateTime(2026, 10, 28, 8, 5, 0)));
            Assert.Null(Conv.ToDb(f, null));
        }
    }

    [Fact]
    public void Parameter_types_and_soft_delete_values()
    {
        Assert.Equal(System.Data.DbType.String, Conv.ParameterType(FieldType.String));
        Assert.Equal(System.Data.DbType.Int64, Conv.ParameterType(FieldType.Id));
        Assert.Equal(System.Data.DbType.Int64, Conv.ParameterType(FieldType.Int));
        Assert.Equal(System.Data.DbType.Int64, Conv.ParameterType(FieldType.Ref));
        Assert.Equal(System.Data.DbType.Decimal, Conv.ParameterType(FieldType.Decimal));
        Assert.Equal(System.Data.DbType.Boolean, Conv.ParameterType(FieldType.Bool));
        Assert.Equal(System.Data.DbType.Date, Conv.ParameterType(FieldType.Date));
        Assert.Equal(System.Data.DbType.DateTimeOffset, Conv.ParameterType(FieldType.DateTime));
        Assert.Throws<NotSupportedException>(() => Conv.ParameterType(FieldType.Enum));

        var entity = TestSupport.Product();
        var now = new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTimeOffset(now), Assert.IsType<DateTimeOffset>(Conv.ToSoftDeleteDb(entity, now)));
    }

    [Fact]
    public void Value_fields_are_stored_as_their_parts()
    {
        var vo = FieldDef.ForValue("billing", new Label("b", "Billing"), SqlServerCustomerModel.Address(), true);
        Assert.Throws<NotSupportedException>(() => Conv.ToDb(vo, "x"));
        Assert.Throws<NotSupportedException>(() => Conv.FromDb(vo, "x"));
    }

    // ---- on the server ---------------------------------------------------------------------------------------------

    private static KeyDef UuidKey() => new([UuidId()], KeySource.Declared, KeyType.Uuid, true, KeyGeneration.None, null);

    /// <summary>One entity with an assigned uuid key and a column of every scalar type the converter handles.</summary>
    internal static EntityDef Sample() => new("catalogue", "Sample",
    [
        Field("name", FieldType.String),
        Field("price", FieldType.Decimal, precision: 12, scale: 2),
        Field("big", FieldType.Decimal, precision: 28, scale: 4),
        Field("at", FieldType.DateTime),
        Field("day", FieldType.Date),
        Field("flag", FieldType.Bool),
        Field("count", FieldType.Int),
    ], key: UuidKey());

    internal static EntityDef BoundedSample()
    {
        var name = new FieldDef("name", FieldType.String, "name", Label.ForField("catalogue", "Sample", "name"), required: true, max: 100);
        var rest = Sample().Fields.Where(f => f.Name != "name" && f.Name != "id" && f.Name != "deletedAt");
        return new("catalogue", "Sample", [name, .. rest], key: UuidKey());
    }

    private static Dictionary<string, object?> Row(SqlServerProvider p, EntityDef entity, string id, IReadOnlyDictionary<string, object?> values)
    {
        var bound = values.ToDictionary(kv => entity.Field(kv.Key)!.Column, kv => p.Values.ToDb(entity.Field(kv.Key)!, kv.Value));
        bound["id"] = p.Values.ToDb(entity.Id, id);
        return bound;
    }

    internal static void Insert(SqlServerProvider p, System.Data.Common.DbConnection c, Dictionary<string, object?> row)
    {
        var columns = string.Join(", ", row.Keys.Select(k => $"\"{k}\""));
        var parameters = string.Join(", ", row.Keys.Select(k => "@" + k));
        c.Execute($"INSERT INTO \"catalogue_sample\" ({columns}) VALUES ({parameters})", new DynamicParameters(row));
    }

    [DbFact]
    public void Values_round_trip_through_a_table()
    {
        using var db = new TestDb();
        using var c = db.Open();
        var entity = BoundedSample();
        Exec(c, string.Join("\n", Karu.Data.Schema.SchemaOperation.ForNewEntity(entity).Select(db.Provider.Ddl.Render)));

        const string id = "0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11";
        const string text = "Ärger 😀 ﬁ";
        Insert(db.Provider, c, Row(db.Provider, entity, id, new Dictionary<string, object?>
        {
            ["name"] = text, ["price"] = 150m, ["big"] = 123456789012345678901234.5678m,
            ["at"] = "2026-10-28T09:05:00+01:00", ["day"] = "2026-10-28", ["flag"] = true, ["count"] = 12,
        }));

        var row = (IDictionary<string, object>)c.QuerySingle<dynamic>("SELECT * FROM catalogue_sample");
        object? Read(string name) => db.Provider.Values.FromDb(entity.Field(name)!, row[Naming.Column(name)]);

        Assert.Equal(id, db.Provider.Values.FromDb(entity.Id, row["id"]));
        Assert.IsType<Guid>(row["id"]);
        Assert.Equal(text, Read("name"));
        var price = Assert.IsType<decimal>(Read("price"));
        Assert.Equal(150.00m, price);
        Assert.Equal(2, price.Scale);
        Assert.Equal("150.00", Scalar(c, "SELECT CONVERT(varchar(20), price) FROM catalogue_sample"));
        Assert.Equal(123456789012345678901234.5678m, Read("big"));
        Assert.Equal(new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc), Read("at"));
        Assert.Equal(0, Scalar(c, "SELECT DATEPART(TZOFFSET, at) FROM catalogue_sample"));
        Assert.Equal(new DateOnly(2026, 10, 28), Read("day"));
        Assert.Equal(true, Read("flag"));
        Assert.Equal(12, Read("count"));
        Assert.Equal(1, Scalar(c, $"SELECT COUNT(*) FROM catalogue_sample WHERE name = N'{text}'"));
        // The server's own text of a uuid is upper case; Karu never converts in SQL, it reads the Guid.
        Assert.Equal(id.ToUpperInvariant(), Scalar(c, "SELECT CONVERT(nvarchar(36), id) FROM catalogue_sample"));
    }

    [DbFact]
    public void A_bound_uuid_is_a_uniqueidentifier_a_bound_datetime_a_datetimeoffset_and_a_bound_date_a_date()
    {
        using var db = new TestDb();
        using var c = db.Open();
        var entity = BoundedSample();
        var parameters = new DynamicParameters(new Dictionary<string, object?>
        {
            ["id"] = db.Provider.Values.ToDb(entity.Id, "0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11"),
            ["at"] = db.Provider.Values.ToDb(entity.Field("at")!, "2026-10-28T09:05:00+01:00"),
            ["day"] = db.Provider.Values.ToDb(entity.Field("day")!, "2026-10-28"),
        });
        Assert.Equal("uniqueidentifier", c.ExecuteScalar<string>("SELECT CONVERT(varchar(40), SQL_VARIANT_PROPERTY(@id, 'BaseType'))", parameters));
        Assert.Equal("datetimeoffset", c.ExecuteScalar<string>("SELECT CONVERT(varchar(40), SQL_VARIANT_PROPERTY(@at, 'BaseType'))", parameters));
        Assert.Equal("date", c.ExecuteScalar<string>("SELECT CONVERT(varchar(40), SQL_VARIANT_PROPERTY(@day, 'BaseType'))", parameters));
    }
}
