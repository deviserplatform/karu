using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>Code-built operations of add-alter-migrations D12 (no diff): the sample Product, as the diff rebuilds its
/// old side from the snapshot, and the changed Product of the alter goldens. Reused (or copied) by the PlanAll check of
/// group 7.</summary>
internal static class AlterProductFixture
{
    public const string Summary =
        "Catalogue.Product: add ean; rename warrantyMonths to warrantyPeriod; change price (decimal 12,2 to 15,2); " +
        "change status (enum to string); unique name";

    /// <summary>An old column as the diff rebuilds it from the snapshot: column from Naming, label (name, name), no enum
    /// values, min, max or default; precision and scale as stored (0 for every type but decimal).</summary>
    public static FieldDef Old(string name, FieldType type, bool required = true, bool unique = false,
        int precision = 0, int scale = 0, string? target = null) =>
        new(name, type, type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name), new Label(name, name),
            required: required, unique: unique, precision: precision, scale: scale,
            target: target is null ? null : new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    /// <summary>A model field as the metamodel builder loads it (default precision and scale unless given).</summary>
    public static FieldDef New(string name, FieldType type, bool required = true, bool unique = false,
        int precision = FieldDef.DefaultPrecision, int scale = FieldDef.DefaultScale, string? target = null,
        IReadOnlyList<string>? values = null, string? defaultValue = null, decimal? max = null, string? renamedFrom = null) =>
        new(name, type, type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            Label.ForField("catalogue", "Product", name), required: required, unique: unique, max: max, enumValues: values,
            precision: precision, scale: scale,
            target: target is null ? null : new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)),
            defaultValue: defaultValue, renamedFrom: renamedFrom);

    /// <summary>samples/backoffice Catalogue.Product as rebuilt from the snapshot.</summary>
    public static EntityDef OldProduct() => new("catalogue", "Product",
    [
        Old("sku", FieldType.String, unique: true),
        Old("name", FieldType.String),
        Old("brand", FieldType.Ref, target: "Brand"),
        Old("category", FieldType.Ref, target: "Category"),
        Old("price", FieldType.Decimal, precision: 12, scale: 2),
        Old("warrantyMonths", FieldType.Int),
        Old("status", FieldType.Enum),
    ]);

    /// <summary>Product changed: name unique, price 15,2, warrantyMonths renamed to warrantyPeriod, status a string,
    /// optional ean (max 13) appended last.</summary>
    public static EntityDef NewProduct() => new("catalogue", "Product",
    [
        New("sku", FieldType.String, unique: true),
        New("name", FieldType.String, unique: true),
        New("brand", FieldType.Ref, target: "Brand"),
        New("category", FieldType.Ref, target: "Category"),
        New("price", FieldType.Decimal, precision: 15, scale: 2),
        New("warrantyPeriod", FieldType.Int, renamedFrom: "warrantyMonths"),
        New("status", FieldType.String),
        New("ean", FieldType.String, required: false, max: 13),
    ]);

    /// <summary>The D12 AlterTable: columns in new field order, conversions and fills from <see cref="Conversions"/>.</summary>
    public static AlterTable Operation()
    {
        var (old, @new) = (OldProduct(), NewProduct());
        AlterColumn Change(string from, string to)
        {
            var (o, n) = (old.Field(from)!, @new.Field(to)!);
            return new AlterColumn(o, n, Conversions.Classify(o, n));
        }
        var ean = @new.Field("ean")!;
        return new AlterTable(@new, Summary,
            [Change("price", "price"), Change("warrantyMonths", "warrantyPeriod"), Change("status", "status"),
                new AddColumn(ean, Conversions.Fill(ean))],
            [], [], [new CreateUniqueIndex("catalogue_product", "name")]);
    }
}

public class AlterDdlTests
{
    private static string Render(SchemaOperation op) => new SqliteProvider(":memory:").Ddl.Render(op);

    private static AlterTable Alter(EntityDef entity, string summary, IReadOnlyList<ColumnChange> columns,
        IReadOnlyList<string>? dropped = null, IReadOnlyList<SchemaOperation>? created = null) =>
        new(entity, summary, columns, dropped ?? [], [], created ?? []);

    /// <summary>sqlite-dialect "Alter DDL for Product": the D12 operations against the golden, byte for byte.</summary>
    [Fact]
    public void Alter_product_matches_golden_byte_for_byte()
    {
        var op = AlterProductFixture.Operation();
        Assert.Equal(ConversionKind.Cast, ((AlterColumn)op.Columns[0]).Conversion.Kind);
        Assert.Equal(new FillNull(), ((AddColumn)op.Columns[3]).Fill);
        var actual = Render(op) + "\n";
        var path = Path.Combine(GoldenDir, "alter_product.sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        Assert.Equal(File.ReadAllBytes(path), System.Text.Encoding.UTF8.GetBytes(actual));

        Assert.StartsWith("-- " + AlterProductFixture.Summary + "\nCREATE TABLE \"karu_new_catalogue_product\" (\n", actual);
        Assert.Contains("INSERT INTO \"karu_new_catalogue_product\" (\"id\", \"deleted_at\", ", actual);
        Assert.Contains("\"warranty_months\", \"status\", NULL FROM \"catalogue_product\";", actual);
        Assert.Contains("\n\nDROP TABLE \"catalogue_product\";\n\n", actual);
        Assert.Contains("ALTER TABLE \"karu_new_catalogue_product\" RENAME TO \"catalogue_product\";", actual);
        foreach (var index in new[] { "ux_catalogue_product_sku", "ux_catalogue_product_name", "ix_catalogue_product_brand_id", "ix_catalogue_product_category_id" })
            Assert.Contains($"\"{index}\"", actual);
        Assert.DoesNotContain("PRAGMA", actual);
    }

    /// <summary>sqlite-dialect "Index-only change".</summary>
    [Fact]
    public void Index_only_change_emits_only_the_index_statements()
    {
        var product = AlterProductFixture.NewProduct();
        var sql = Render(Alter(product, "Catalogue.Product: unique name", [],
            created: [new CreateUniqueIndex("catalogue_product", "name")]));
        Assert.Equal("-- Catalogue.Product: unique name\n" +
            "CREATE UNIQUE INDEX \"ux_catalogue_product_name\" ON \"catalogue_product\" (\"name\") WHERE \"deleted_at\" IS NULL;", sql);
    }

    [Fact]
    public void Dropped_unique_index_is_dropped_without_a_rebuild()
    {
        var sql = Render(Alter(AlterProductFixture.NewProduct(), "Catalogue.Product: not unique sku", [],
            dropped: ["ux_catalogue_product_sku"]));
        Assert.Equal("-- Catalogue.Product: not unique sku\nDROP INDEX \"ux_catalogue_product_sku\";", sql);
    }

    /// <summary>sqlite-dialect "Same storage on SQLite": decimal 12 to 15, and enum to string.</summary>
    [Fact]
    public void Same_storage_emits_only_the_comment()
    {
        var (old, @new) = (AlterProductFixture.OldProduct(), AlterProductFixture.NewProduct());
        AlterColumn Change(string name) => new(old.Field(name)!, @new.Field(name)!, Conversions.Classify(old.Field(name)!, @new.Field(name)!));

        Assert.Equal("-- Catalogue.Product: change price (decimal 12,2 to 15,2)\n-- SQLite storage does not change for price",
            Render(Alter(@new, "Catalogue.Product: change price (decimal 12,2 to 15,2)", [Change("price")])));
        Assert.Equal("-- Catalogue.Product: change status (enum to string)\n-- SQLite storage does not change for status",
            Render(Alter(@new, "Catalogue.Product: change status (enum to string)", [Change("status")])));
        Assert.Equal("-- s\n-- SQLite storage does not change for price, status",
            Render(Alter(@new, "s", [Change("price"), Change("status")])));
    }

    [Fact]
    public void Same_storage_beside_a_new_index_emits_only_the_index()
    {
        var (old, @new) = (AlterProductFixture.OldProduct(), AlterProductFixture.NewProduct());
        var price = new AlterColumn(old.Field("price")!, @new.Field("price")!, Conversions.Classify(old.Field("price")!, @new.Field("price")!));
        var sql = Render(Alter(@new, "s", [price], created: [new CreateUniqueIndex("catalogue_product", "name")]));
        Assert.Equal("-- s\nCREATE UNIQUE INDEX \"ux_catalogue_product_name\" ON \"catalogue_product\" (\"name\") WHERE \"deleted_at\" IS NULL;", sql);
    }

    [Fact]
    public void Narrower_decimal_rebuilds_through_a_placeholder_although_the_storage_stays_real()
    {
        var o = AlterProductFixture.Old("price", FieldType.Decimal, precision: 12, scale: 2);
        var n = AlterProductFixture.New("price", FieldType.Decimal, precision: 12, scale: 1);
        var entity = new EntityDef("catalogue", "Product", [n]);
        var sql = Render(Alter(entity, "s", [new AlterColumn(o, n, Conversions.Classify(o, n))]));
        Assert.Contains("SELECT \"id\", \"deleted_at\", karu_review('Catalogue.Product.price: decimal 12,2 to 12,1', \"price\") FROM \"catalogue_product\";", sql);
    }

    [Fact]
    public void Required_field_added_without_a_default_fills_through_a_placeholder()
    {
        var ean = AlterProductFixture.New("ean", FieldType.String);
        var entity = new EntityDef("catalogue", "Product", [ean]);
        var sql = Render(Alter(entity, "s", [new AddColumn(ean, Conversions.Fill(ean))]));
        Assert.Contains("\"ean\" TEXT NOT NULL", sql);
        Assert.Contains("SELECT \"id\", \"deleted_at\", karu_review('Catalogue.Product.ean: value for existing rows') FROM", sql);
    }

    [Fact]
    public void Dropped_column_is_left_out_of_the_copy()
    {
        var sku = AlterProductFixture.New("sku", FieldType.String);
        var entity = new EntityDef("catalogue", "Product", [sku]);
        var sql = Render(Alter(entity, "s", [new DropColumn(AlterProductFixture.Old("legacyCode", FieldType.String, required: false))]));
        Assert.Contains("INSERT INTO \"karu_new_catalogue_product\" (\"id\", \"deleted_at\", \"sku\") SELECT \"id\", \"deleted_at\", \"sku\" FROM \"catalogue_product\";", sql);
        Assert.DoesNotContain("legacy_code", sql);
    }

    [Fact]
    public void Copy_expressions_follow_the_d7_table()
    {
        var entity = new EntityDef("catalogue", "Product", [Field("x", FieldType.String)]);
        string Copy(FieldDef o, FieldDef n) => SqliteConversions.Copy(entity, new AlterColumn(o, n, Conversions.Classify(o, n)));
        FieldDef O(FieldType t, int p = 0, int s = 0) => AlterProductFixture.Old("x", t, required: false, precision: p, scale: s);
        FieldDef N(FieldType t, int p = 15, int s = 2) => AlterProductFixture.New("x", t, required: false, precision: p, scale: s);

        Assert.Equal("CAST(\"x\" AS REAL)", Copy(O(FieldType.Int), N(FieldType.Decimal)));
        Assert.Equal("CAST(\"x\" AS TEXT)", Copy(O(FieldType.Int), N(FieldType.String)));
        Assert.Equal("CASE \"x\" WHEN 1 THEN 'true' WHEN 0 THEN 'false' END", Copy(O(FieldType.Bool), N(FieldType.String)));
        Assert.Equal("CASE WHEN \"x\" IS NULL THEN NULL ELSE printf('%.3f', \"x\") END", Copy(O(FieldType.Decimal, 12, 3), N(FieldType.String)));
        Assert.Equal("\"x\"", Copy(O(FieldType.Decimal, 12, 2), N(FieldType.Decimal, 15, 2)));
        Assert.Equal("\"x\"", Copy(O(FieldType.Date), N(FieldType.String)));
        Assert.Equal("\"x\"", Copy(O(FieldType.DateTime), N(FieldType.String)));
        Assert.Equal("\"x\"", Copy(O(FieldType.String), N(FieldType.Enum)));
        Assert.Equal("karu_review('Catalogue.Product.x: string to int', \"x\")", Copy(O(FieldType.String), N(FieldType.Int)));

        var grade = AlterProductFixture.New("x", FieldType.Enum, values: ["A", "B"], defaultValue: "A");
        Assert.Equal("COALESCE(\"x\", 'A')", Copy(O(FieldType.Enum), grade));
        Assert.Equal("'A'", SqliteConversions.Fill(entity, new AddColumn(grade, Conversions.Fill(grade))));
        Assert.Equal("NULL", SqliteConversions.Fill(entity, new AddColumn(N(FieldType.Int), Conversions.Fill(N(FieldType.Int)))));
    }
}
