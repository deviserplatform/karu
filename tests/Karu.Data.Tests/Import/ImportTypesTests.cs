using Karu.Data.Import;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Tests.Import;

public class ImportTypesTests
{
    private const string Pg = "postgresql";
    private const string Lite = "sqlite";

    private static SchemaColumn Col(string native, TypeFamily family, int? length = null, int? precision = null, int? scale = null,
        bool nullable = true, string? def = null, bool identity = false) =>
        new("c", native, family, length, precision, scale, nullable, def, identity, null);

    private static ImportFieldShape Shape(SchemaColumn c, string dialect)
    {
        var r = ImportTypes.Map(c, dialect);
        Assert.False(r.Ignored);
        return r.Shape!;
    }

    [Theory]
    [InlineData(Pg, "integer", TypeFamily.Integer)]
    [InlineData(Pg, "smallint", TypeFamily.Integer)]
    [InlineData(Lite, "INTEGER", TypeFamily.Integer)]
    [InlineData(Lite, "INT", TypeFamily.Integer)]
    [InlineData(Lite, "BIGINT", TypeFamily.Integer)]
    [InlineData(Lite, "unsigned  big int", TypeFamily.Integer)]
    [InlineData(Lite, "INT8", TypeFamily.Integer)]
    public void Integer_is_int(string dialect, string native, TypeFamily family)
    {
        var r = ImportTypes.Map(Col(native, family), dialect);
        Assert.Equal(new ImportFieldShape(FieldType.Int, false, null, null, null, null), r.Shape);
        Assert.Null(r.Warning);
        Assert.Equal("int", r.Shape!.TypeName);
    }

    [Theory]
    [InlineData(Pg, "numeric(10,2)")]
    [InlineData(Lite, "DECIMAL(10,2)")]
    public void Decimal_with_a_precision_keeps_precision_and_scale(string dialect, string native)
    {
        var r = ImportTypes.Map(Col(native, TypeFamily.Decimal, precision: 10, scale: 2), dialect);
        Assert.Equal(new ImportFieldShape(FieldType.Decimal, false, null, 10, 2, null), r.Shape);
        Assert.Null(r.Warning);
    }

    [Fact]
    public void Decimal_precision_28_is_mapped_and_29_is_not()
    {
        Assert.Equal(28, Shape(Col("numeric(28,4)", TypeFamily.Decimal, precision: 28, scale: 4), Pg).Precision);
        Assert.True(ImportTypes.Map(Col("numeric(29,4)", TypeFamily.Decimal, precision: 29, scale: 4), Pg).Ignored);
        var lite = ImportTypes.Map(Col("NUMERIC(29,4)", TypeFamily.Decimal, precision: 29, scale: 4), Lite);
        Assert.Equal((15, 2), (lite.Shape!.Precision, lite.Shape.Scale));
        Assert.NotNull(lite.Warning);
    }

    [Theory]
    [InlineData("numeric")]
    [InlineData("money")]
    public void PostgreSql_decimal_without_precision_is_ignored(string native)
    {
        var r = ImportTypes.Map(Col(native, TypeFamily.Decimal), Pg);
        Assert.True(r.Ignored);
        Assert.Equal($"column 'c' has type '{native}' without a precision of 1 to 28; it is ignored", r.Warning);
    }

    [Fact]
    public void Sqlite_numeric_without_precision_uses_the_model_default_with_a_warning()
    {
        var r = ImportTypes.Map(Col("NUMERIC", TypeFamily.Decimal), Lite);
        Assert.Equal(new ImportFieldShape(FieldType.Decimal, false, null, 15, 2, null), r.Shape);
        Assert.Equal("column 'c' has type 'NUMERIC' without a precision of 1 to 28; imported as decimal(15, 2)", r.Warning);
    }

    [Fact]
    public void Real_is_ignored_on_postgresql_and_decimal_with_a_warning_on_sqlite()
    {
        var pg = ImportTypes.Map(Col("real", TypeFamily.Real), Pg);
        Assert.True(pg.Ignored);
        Assert.Equal("column 'c' has floating-point type 'real'; it is ignored", pg.Warning);
        Assert.True(ImportTypes.Map(Col("double precision", TypeFamily.Real), Pg).Ignored);

        var lite = ImportTypes.Map(Col("REAL", TypeFamily.Real), Lite);
        Assert.Equal(new ImportFieldShape(FieldType.Decimal, false, null, 15, 2, null), lite.Shape);
        Assert.Equal("column 'c' has type 'REAL' and holds floating-point values; imported as decimal(15, 2)", lite.Warning);
    }

    [Fact]
    public void Text_maps_to_string_with_its_length()
    {
        Assert.Equal(new ImportFieldShape(FieldType.String, false, 40, null, null, null),
            Shape(Col("character varying(40)", TypeFamily.Text, length: 40), Pg));
        Assert.Equal(new ImportFieldShape(FieldType.String, false, null, null, null, null),
            Shape(Col("text", TypeFamily.Text), Pg));
        Assert.Equal(40, Shape(Col("VARCHAR(40)", TypeFamily.Text, length: 40), Lite).Max);
        Assert.Null(Shape(Col("TEXT", TypeFamily.Text), Lite).Max);
        Assert.Equal("string", Shape(Col("TEXT", TypeFamily.Text), Lite).TypeName);
    }

    [Fact]
    public void Fixed_length_char_keeps_its_native_text_as_the_physical_type()
    {
        var pg = Shape(Col("character(8)", TypeFamily.Text, length: 8), Pg);
        Assert.Equal((8, "character(8)"), (pg.Max, pg.PhysicalType));
        var lite = Shape(Col("CHAR(8)", TypeFamily.Text, length: 8), Lite);
        Assert.Equal((8, "CHAR(8)"), (lite.Max, lite.PhysicalType));
        Assert.Null(Shape(Col("character varying(8)", TypeFamily.Text, length: 8), Pg).PhysicalType);
        Assert.Null(Shape(Col("VARCHAR(8)", TypeFamily.Text, length: 8), Lite).PhysicalType);
        Assert.Null(Shape(Col("NCHAR(8)", TypeFamily.Text, length: 8), Lite).PhysicalType);
        Assert.Null(Shape(Col("bpchar", TypeFamily.Text), Pg).PhysicalType);
    }

    [Theory]
    [InlineData(Pg, "boolean", TypeFamily.Boolean, FieldType.Bool, "bool")]
    [InlineData(Lite, "BOOLEAN", TypeFamily.Boolean, FieldType.Bool, "bool")]
    [InlineData(Pg, "date", TypeFamily.Date, FieldType.Date, "date")]
    [InlineData(Lite, "DATE", TypeFamily.Date, FieldType.Date, "date")]
    [InlineData(Pg, "timestamp with time zone", TypeFamily.DateTime, FieldType.DateTime, "datetime")]
    [InlineData(Lite, "TIMESTAMP", TypeFamily.DateTime, FieldType.DateTime, "datetime")]
    [InlineData(Lite, "DATETIME", TypeFamily.DateTime, FieldType.DateTime, "datetime")]
    public void Simple_families(string dialect, string native, TypeFamily family, FieldType type, string typeName)
    {
        var shape = Shape(Col(native, family), dialect);
        Assert.Equal(type, shape.Type);
        Assert.Equal(typeName, shape.TypeName);
        Assert.Null(shape.PhysicalType);
    }

    [Fact]
    public void Timestamp_without_time_zone_carries_the_physical_type_timestamp_on_postgresql_only()
    {
        Assert.Equal("timestamp", Shape(Col("timestamp without time zone", TypeFamily.DateTime), Pg).PhysicalType);
        Assert.Equal("timestamp", Shape(Col("timestamp(3) without time zone", TypeFamily.DateTime), Pg).PhysicalType);
        Assert.Null(Shape(Col("timestamp with time zone", TypeFamily.DateTime), Pg).PhysicalType);
        Assert.Null(Shape(Col("timestamp without time zone", TypeFamily.DateTime), Lite).PhysicalType);
    }

    [Theory]
    [InlineData(Pg, "uuid", TypeFamily.Uuid)]
    [InlineData(Pg, "jsonb", TypeFamily.Json)]
    [InlineData(Pg, "bytea", TypeFamily.Binary)]
    [InlineData(Pg, "inet", TypeFamily.Other)]
    [InlineData(Lite, "BLOB", TypeFamily.Binary)]
    public void Unsupported_types_are_ignored_with_a_warning_naming_column_and_type(string dialect, string native, TypeFamily family)
    {
        var r = ImportTypes.Map(Col(native, family), dialect);
        Assert.True(r.Ignored);
        Assert.Equal($"column 'c' has type '{native}', which is not supported; it is ignored", r.Warning);
    }

    // The SQLite introspector gives these declared types NUMERIC affinity (family Decimal); they hold text, not numbers.
    [Theory]
    [InlineData("UUID")]
    [InlineData("uuid")]
    [InlineData("GUID")]
    [InlineData("UNIQUEIDENTIFIER")]
    [InlineData("JSON")]
    [InlineData("JSONB")]
    public void Sqlite_uuid_and_json_declared_types_are_ignored_despite_numeric_affinity(string native)
    {
        var r = ImportTypes.Map(Col(native, TypeFamily.Decimal), Lite);
        Assert.True(r.Ignored);
        Assert.Equal($"column 'c' has type '{native}', which is not supported; it is ignored", r.Warning);
    }

    // Review finding 2: the model's int is 32 bits, so a PostgreSQL bigint column is mapped with a warning.
    [Theory]
    [InlineData("bigint")]
    [InlineData("int8")]
    public void A_postgresql_bigint_column_is_int_with_a_warning(string native)
    {
        var r = ImportTypes.Map(Col(native, TypeFamily.Integer), Pg);
        Assert.Equal(new ImportFieldShape(FieldType.Int, false, null, null, null, null), r.Shape);
        Assert.Equal($"column 'c' has type '{native}'; imported as int, so a value outside the 32-bit range fails to read", r.Warning);
    }

    // Review finding 1: SQLite affinity gives these declared types NUMERIC or INTEGER affinity, but the columns keep text
    // ('2024-05-01 10:00:00', '10:00', 'POINT(1 2)'), so reading them as decimal or int fails.
    [Theory]
    [InlineData("DATETIME2", TypeFamily.Decimal)]
    [InlineData("TIME", TypeFamily.Decimal)]
    [InlineData("TIMESTAMPTZ", TypeFamily.Decimal)]
    [InlineData("BIT", TypeFamily.Decimal)]
    [InlineData("POINT", TypeFamily.Integer)]
    [InlineData("INTERVAL", TypeFamily.Integer)]
    public void Sqlite_types_with_numeric_affinity_but_no_numeric_name_are_ignored(string native, TypeFamily family)
    {
        var r = ImportTypes.Map(Col(native, family), Lite);
        Assert.True(r.Ignored);
        Assert.Equal($"column 'c' has type '{native}', which is not supported; it is ignored", r.Warning);
    }

    [Theory]
    [InlineData("NUMERIC")]
    [InlineData("NUMBER")]
    [InlineData("MONEY")]
    [InlineData("decimal (10, 2)")]
    public void Sqlite_numeric_type_names_are_decimal(string native)
    {
        var r = ImportTypes.Map(Col(native, TypeFamily.Decimal), Lite);
        Assert.Equal(FieldType.Decimal, Assert.IsType<ImportFieldShape>(r.Shape).Type);
    }

    [Theory]
    [InlineData(Lite, "INTEGER", true)]
    [InlineData(Lite, "BIGINT", true)]
    [InlineData(Lite, "POINT", false)]
    [InlineData(Pg, "integer", true)]
    public void Integer_columns_for_keys_and_references(string dialect, string native, bool expected) =>
        Assert.Equal(expected, ImportTypes.IsInteger(Col(native, TypeFamily.Integer), dialect));

    [Fact]
    public void An_empty_declared_type_is_ignored()
    {
        var r = ImportTypes.Map(Col("", TypeFamily.Other), Lite);
        Assert.True(r.Ignored);
        Assert.Equal("column 'c' has no declared type; it is ignored", r.Warning);
    }

    [Theory]
    [InlineData(false, null, false, true)]   // NOT NULL, no default, not identity
    [InlineData(false, "0", false, false)]   // default
    [InlineData(false, null, true, false)]   // identity
    [InlineData(true, null, false, false)]   // nullable
    public void Required_means_not_null_without_default_or_identity(bool nullable, string? def, bool identity, bool required)
    {
        var c = Col("integer", TypeFamily.Integer, nullable: nullable, def: def, identity: identity);
        Assert.Equal(required, ImportTypes.IsRequired(c));
        Assert.Equal(required, Shape(c, Pg).Required);
        Assert.Equal(required, Shape(c, Lite).Required);
    }

    [Fact]
    public void Ignored_columns_report_required_through_the_helper()
    {
        Assert.True(ImportTypes.IsRequired(Col("uuid", TypeFamily.Uuid, nullable: false)));
    }

    [Fact]
    public void Key_physical_type_is_the_native_type_on_postgresql_and_absent_on_sqlite()
    {
        Assert.Equal("bigint", ImportTypes.KeyPhysicalType(Col("bigint", TypeFamily.Integer), Pg));
        Assert.Null(ImportTypes.KeyPhysicalType(Col("INTEGER", TypeFamily.Integer), Lite));
    }

    [Fact]
    public void An_unknown_dialect_is_refused() =>
        Assert.Throws<ArgumentException>(() => ImportTypes.Map(Col("integer", TypeFamily.Integer), "mysql"));
}
