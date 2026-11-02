using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// Code-built fixtures for the add-alter-migrations PostgreSQL tests (design D12). <see cref="OldField"/> builds a
/// field the way the diff rebuilds it from a snapshot column (label <c>new Label(name, name)</c>, no enum values, no
/// min/max/default). <see cref="SampleProductOld"/> and <see cref="SampleProductNew"/> with <see cref="AlterProduct"/>
/// are the operations of the golden <c>golden/alter_product.postgresql.sql</c>.
/// </summary>
internal static class AlterFixtures
{
    public const string Table = "catalogue_product";

    /// <summary>A field as the diff rebuilds it from the snapshot.</summary>
    public static FieldDef OldField(string name, FieldType type, bool required = true, bool unique = false,
        int precision = FieldDef.DefaultPrecision, int scale = FieldDef.DefaultScale, string? target = null) =>
        new(name, type, type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name), new Label(name, name),
            required: required, unique: unique, precision: precision, scale: scale,
            target: target is null ? null : new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    /// <summary>A model field of Catalogue.Product.</summary>
    public static FieldDef NewField(string name, FieldType type, bool required = true, bool unique = false,
        int precision = FieldDef.DefaultPrecision, int scale = FieldDef.DefaultScale, IReadOnlyList<string>? values = null,
        string? defaultValue = null, string? renamedFrom = null, decimal? max = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required: required, unique: unique,
            max: max, enumValues: values, precision: precision, scale: scale, defaultValue: defaultValue, renamedFrom: renamedFrom);

    /// <summary>A model reference field of Catalogue.Product.</summary>
    public static FieldDef NewRef(string name, string target, bool required = true, string? renamedFrom = null) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", "Product", name), required: required,
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)), renamedFrom: renamedFrom);

    public static EntityDef Product(params FieldDef[] fields) => new("catalogue", "Product", fields);

    public static AlterTable Alter(EntityDef entity, string summary, IReadOnlyList<ColumnChange> columns,
        IReadOnlyList<string>? dropped = null, IReadOnlyList<(string From, string To)>? renamed = null,
        IReadOnlyList<SchemaOperation>? created = null) =>
        new(entity, summary, columns, dropped ?? [], renamed ?? [], created ?? []);

    public static AlterColumn Change(FieldDef old, FieldDef @new) => new(old, @new, Conversions.Classify(old, @new));

    public static AddColumn Add(FieldDef field) => new(field, Conversions.Fill(field));

    /// <summary>The sample's Catalogue.Product as the model declares it (samples/backoffice; 0001_create_catalogue).</summary>
    public static EntityDef SampleProductModel() => Product(
        NewField("sku", FieldType.String, unique: true),
        NewField("name", FieldType.String),
        NewRef("brand", "Brand"),
        NewRef("category", "Category"),
        NewField("price", FieldType.Decimal, precision: 12, scale: 2),
        NewField("warrantyMonths", FieldType.Int),
        NewField("status", FieldType.Enum, values: ["Draft", "Active", "Discontinued"], defaultValue: "Draft"));

    /// <summary>The sample's Catalogue.Product fields as rebuilt from its snapshot (the old side of D12).</summary>
    public static IReadOnlyList<FieldDef> SampleProductOld() =>
    [
        OldField("sku", FieldType.String, unique: true),
        OldField("name", FieldType.String),
        OldField("brand", FieldType.Ref, target: "Brand"),
        OldField("category", FieldType.Ref, target: "Category"),
        OldField("price", FieldType.Decimal, precision: 12, scale: 2),
        OldField("warrantyMonths", FieldType.Int),
        OldField("status", FieldType.Enum),
    ];

    /// <summary>D12's new Product: <c>name</c> unique, <c>price</c> 15,2, <c>warrantyMonths</c> renamed to
    /// <c>warrantyPeriod</c>, <c>status</c> enum to string, optional <c>ean</c> (max 13) appended last.</summary>
    public static EntityDef SampleProductNew() => Product(
        NewField("sku", FieldType.String, unique: true),
        NewField("name", FieldType.String, unique: true),
        NewRef("brand", "Brand"),
        NewRef("category", "Category"),
        NewField("price", FieldType.Decimal, precision: 15, scale: 2),
        NewField("warrantyPeriod", FieldType.Int, renamedFrom: "warrantyMonths"),
        NewField("status", FieldType.String),
        NewField("ean", FieldType.String, required: false, max: 13));

    public const string AlterProductSummary =
        "Catalogue.Product: add ean; rename warrantyMonths to warrantyPeriod; change price (decimal 12,2 to 15,2); change status (enum to string); unique name";

    /// <summary>The D12 operation, exactly as the diff of the D12 snapshots builds it (cross-group contract).</summary>
    public static AlterTable AlterProduct()
    {
        var old = SampleProductOld().ToDictionary(f => f.Name);
        var @new = SampleProductNew();
        FieldDef N(string name) => @new.Fields.Single(f => f.Name == name);
        return Alter(@new, AlterProductSummary,
            [
                Change(old["price"], N("price")),
                Change(old["warrantyMonths"], N("warrantyPeriod")),
                Change(old["status"], N("status")),
                Add(N("ean")),
            ],
            created: [new CreateUniqueIndex(Table, "name")]);
    }

    /// <summary>One operation rendered the way the existing DDL goldens end: the text plus a final newline.</summary>
    public static string Render(SchemaOperation op) => new PostgreSqlProvider(null).Ddl.Render(op) + "\n";
}

public class AlterDdlTests
{
    private static string Render(SchemaOperation op) => AlterFixtures.Render(op);

    /// <summary>The non-empty lines of a render, which are its statements and the summary comment.</summary>
    private static List<string> Statements(string sql) => [.. sql.Split("\n\n").Select(s => s.Trim())];

    [Fact]
    public void Alter_ddl_for_product_matches_golden_byte_for_byte_without_a_server()
    {
        var op = AlterFixtures.AlterProduct();
        Assert.Equal(new Conversion(ConversionKind.Cast), ((AlterColumn)op.Columns[0]).Conversion);
        Assert.Equal(new Conversion(ConversionKind.Same), ((AlterColumn)op.Columns[1]).Conversion);
        Assert.Equal(new Conversion(ConversionKind.Same), ((AlterColumn)op.Columns[2]).Conversion);
        Assert.Equal(new FillNull(), ((AddColumn)op.Columns[3]).Fill);

        var actual = Render(op);
        AssertGolden("alter_product.postgresql.sql", actual);
        Assert.StartsWith("-- " + AlterFixtures.AlterProductSummary + "\n", actual);
        Assert.Contains("ALTER TABLE \"catalogue_product\" ADD COLUMN \"ean\" text COLLATE \"C\";", actual);
        Assert.Contains("ALTER TABLE \"catalogue_product\" RENAME COLUMN \"warranty_months\" TO \"warranty_period\";", actual);
        Assert.Contains("ALTER TABLE \"catalogue_product\" ALTER COLUMN \"price\" TYPE numeric(15,2) USING \"price\"::numeric(15,2);", actual);
        Assert.Contains("CREATE UNIQUE INDEX \"ux_catalogue_product_name\" ON \"catalogue_product\" (\"name\") WHERE \"deleted_at\" IS NULL;", actual);
        Assert.DoesNotContain("\"status\"", actual[actual.IndexOf('\n')..]); // enum to string: no type statement
        Assert.DoesNotContain("NOT NULL", actual);
    }

    [Fact]
    public void Statement_order_is_D8s_whatever_the_column_list_order()
    {
        var old = AlterFixtures.OldField("legacy", FieldType.String, required: false, unique: true);
        var keep = AlterFixtures.OldField("name", FieldType.String);
        var renamedOld = AlterFixtures.OldField("warrantyMonths", FieldType.Int);
        var entity = AlterFixtures.Product(
            AlterFixtures.NewField("name", FieldType.String, required: false),
            AlterFixtures.NewField("warrantyPeriod", FieldType.Int, renamedFrom: "warrantyMonths"),
            AlterFixtures.NewField("ean", FieldType.String, required: false, unique: true));
        var f = entity.Fields.ToDictionary(x => x.Name);
        var op = AlterFixtures.Alter(entity, "s",
            [AlterFixtures.Add(f["ean"]), AlterFixtures.Change(keep, f["name"]), new DropColumn(old),
             AlterFixtures.Change(renamedOld, f["warrantyPeriod"])],
            dropped: ["ux_catalogue_product_legacy"], created: [new CreateUniqueIndex(AlterFixtures.Table, "ean")]);

        Assert.Equal(
        [
            "-- s\nDROP INDEX \"ux_catalogue_product_legacy\";",
            "ALTER TABLE \"catalogue_product\" DROP COLUMN \"legacy\";",
            "ALTER TABLE \"catalogue_product\" RENAME COLUMN \"warranty_months\" TO \"warranty_period\";",
            "ALTER TABLE \"catalogue_product\" ALTER COLUMN \"name\" DROP NOT NULL;",
            "ALTER TABLE \"catalogue_product\" ADD COLUMN \"ean\" text COLLATE \"C\";",
            "CREATE UNIQUE INDEX \"ux_catalogue_product_ean\" ON \"catalogue_product\" (\"ean\") WHERE \"deleted_at\" IS NULL;",
        ], Statements(Render(op)));
    }

    [Fact]
    public void Reference_column_renamed_renames_column_index_and_constraint()
    {
        var old = AlterFixtures.OldField("brand", FieldType.Ref, target: "Brand");
        var entity = AlterFixtures.Product(AlterFixtures.NewRef("maker", "Brand", renamedFrom: "brand"));
        var change = AlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(ConversionKind.Same, change.Conversion.Kind);
        Assert.True(change.IsRename);
        var op = AlterFixtures.Alter(entity, "Catalogue.Product: rename brand to maker", [change],
            renamed: [("ix_catalogue_product_brand_id", "ix_catalogue_product_maker_id")]);

        Assert.Equal(
        [
            "-- Catalogue.Product: rename brand to maker\nALTER TABLE \"catalogue_product\" RENAME COLUMN \"brand_id\" TO \"maker_id\";",
            "ALTER INDEX \"ix_catalogue_product_brand_id\" RENAME TO \"ix_catalogue_product_maker_id\";",
            "ALTER TABLE \"catalogue_product\" RENAME CONSTRAINT \"catalogue_product_brand_id_fkey\" TO \"catalogue_product_maker_id_fkey\";",
        ], Statements(Render(op)));
    }

    [Fact]
    public void Review_conversion_shape_enum_category_to_ref_category_id()
    {
        var old = AlterFixtures.OldField("category", FieldType.Enum);
        var entity = AlterFixtures.Product(AlterFixtures.NewRef("category", "Category"));
        var change = AlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(new Conversion(ConversionKind.Review, "enum to ref"), change.Conversion);
        var op = AlterFixtures.Alter(entity, "Catalogue.Product: change category (enum to ref)", [change],
            created: [new CreateIndex(AlterFixtures.Table, "category_id")]);

        var sql = Render(op);
        Assert.Equal(
        [
            "-- Catalogue.Product: change category (enum to ref)\nALTER TABLE \"catalogue_product\" ADD COLUMN \"category_id\" bigint REFERENCES \"catalogue_category\" (\"id\");",
            "UPDATE \"catalogue_product\" SET \"category_id\" = karu_review('Catalogue.Product.category: enum to ref', \"category\");",
            "ALTER TABLE \"catalogue_product\" ALTER COLUMN \"category_id\" SET NOT NULL;",
            "ALTER TABLE \"catalogue_product\" DROP COLUMN \"category\";",
            "CREATE INDEX \"ix_catalogue_product_category_id\" ON \"catalogue_product\" (\"category_id\");",
        ], Statements(sql));
        Assert.Equal([4], Karu.Data.Migrations.ReviewPlaceholder.Find(sql));
    }

    [Fact]
    public void Same_name_review_uses_karu_new_column_and_renames_it()
    {
        var old = AlterFixtures.OldField("code", FieldType.String, required: false);
        var entity = AlterFixtures.Product(AlterFixtures.NewField("code", FieldType.Int, required: false));
        var op = AlterFixtures.Alter(entity, "s", [AlterFixtures.Change(old, entity.Fields[^1])]);

        Assert.Equal(
        [
            "-- s\nALTER TABLE \"catalogue_product\" ADD COLUMN \"karu_new_code\" integer;",
            "UPDATE \"catalogue_product\" SET \"karu_new_code\" = karu_review('Catalogue.Product.code: string to int', \"code\");",
            "ALTER TABLE \"catalogue_product\" DROP COLUMN \"code\";",
            "ALTER TABLE \"catalogue_product\" RENAME COLUMN \"karu_new_code\" TO \"code\";",
        ], Statements(Render(op)));
    }

    [Fact]
    public void Same_name_reference_review_renames_the_constraint_of_the_new_column()
    {
        var old = AlterFixtures.OldField("brand", FieldType.Ref, target: "Brand");
        var entity = AlterFixtures.Product(AlterFixtures.NewRef("brand", "Supplier"));
        var change = AlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(new Conversion(ConversionKind.Review, "ref Catalogue.Brand to ref Catalogue.Supplier"), change.Conversion);
        var op = AlterFixtures.Alter(entity, "s", [change], dropped: ["ix_catalogue_product_brand_id"],
            created: [new CreateIndex(AlterFixtures.Table, "brand_id")]);

        Assert.Equal(
        [
            "-- s\nDROP INDEX \"ix_catalogue_product_brand_id\";",
            "ALTER TABLE \"catalogue_product\" ADD COLUMN \"karu_new_brand_id\" bigint REFERENCES \"catalogue_supplier\" (\"id\");",
            "UPDATE \"catalogue_product\" SET \"karu_new_brand_id\" = karu_review('Catalogue.Product.brand: ref Catalogue.Brand to ref Catalogue.Supplier', \"brand_id\");",
            "ALTER TABLE \"catalogue_product\" ALTER COLUMN \"karu_new_brand_id\" SET NOT NULL;",
            "ALTER TABLE \"catalogue_product\" DROP COLUMN \"brand_id\";",
            "ALTER TABLE \"catalogue_product\" RENAME COLUMN \"karu_new_brand_id\" TO \"brand_id\";",
            "ALTER TABLE \"catalogue_product\" RENAME CONSTRAINT \"catalogue_product_karu_new_brand_id_fkey\" TO \"catalogue_product_brand_id_fkey\";",
            "CREATE INDEX \"ix_catalogue_product_brand_id\" ON \"catalogue_product\" (\"brand_id\");",
        ], Statements(Render(op)));
    }

    [Fact]
    public void Added_columns_fill_existing_rows_then_set_not_null()
    {
        var entity = AlterFixtures.Product(
            AlterFixtures.NewField("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A"),
            AlterFixtures.NewField("ean", FieldType.String),
            AlterFixtures.NewRef("supplier", "Brand", required: false));
        var op = AlterFixtures.Alter(entity, "s", [.. entity.Fields.Skip(2).Select(AlterFixtures.Add)],
            created: [new CreateIndex(AlterFixtures.Table, "supplier_id")]);

        var sql = Render(op);
        Assert.Equal(
        [
            "-- s\nALTER TABLE \"catalogue_product\" ADD COLUMN \"grade\" text COLLATE \"C\";",
            "UPDATE \"catalogue_product\" SET \"grade\" = 'A';",
            "ALTER TABLE \"catalogue_product\" ALTER COLUMN \"grade\" SET NOT NULL;",
            "ALTER TABLE \"catalogue_product\" ADD COLUMN \"ean\" text COLLATE \"C\";",
            "UPDATE \"catalogue_product\" SET \"ean\" = karu_review('Catalogue.Product.ean: value for existing rows');",
            "ALTER TABLE \"catalogue_product\" ALTER COLUMN \"ean\" SET NOT NULL;",
            "ALTER TABLE \"catalogue_product\" ADD COLUMN \"supplier_id\" bigint REFERENCES \"catalogue_brand\" (\"id\");",
            "CREATE INDEX \"ix_catalogue_product_supplier_id\" ON \"catalogue_product\" (\"supplier_id\");",
        ], Statements(sql));
        Assert.DoesNotContain("DEFAULT", sql);
    }

    [Fact]
    public void Optional_to_required_fills_enum_default_and_sets_not_null()
    {
        var entity = AlterFixtures.Product(
            AlterFixtures.NewField("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A"),
            AlterFixtures.NewField("ean", FieldType.String));
        var op = AlterFixtures.Alter(entity, "s",
        [
            AlterFixtures.Change(AlterFixtures.OldField("grade", FieldType.Enum, required: false), entity.Fields[2]),
            AlterFixtures.Change(AlterFixtures.OldField("ean", FieldType.String, required: false), entity.Fields[3]),
        ]);

        Assert.Equal(
        [
            "-- s\nUPDATE \"catalogue_product\" SET \"grade\" = 'A' WHERE \"grade\" IS NULL;",
            "ALTER TABLE \"catalogue_product\" ALTER COLUMN \"grade\" SET NOT NULL;",
            "ALTER TABLE \"catalogue_product\" ALTER COLUMN \"ean\" SET NOT NULL;",
        ], Statements(Render(op)));
    }

    [Theory]
    [InlineData(FieldType.Int, FieldType.Decimal, "\"x\"::numeric(15,2)")]
    [InlineData(FieldType.Int, FieldType.String, "\"x\"::text")]
    [InlineData(FieldType.Decimal, FieldType.String, "\"x\"::text")]
    [InlineData(FieldType.Bool, FieldType.String, "CASE WHEN \"x\" THEN 'true' WHEN NOT \"x\" THEN 'false' END")]
    [InlineData(FieldType.Date, FieldType.String, "to_char(\"x\", 'YYYY-MM-DD')")]
    [InlineData(FieldType.DateTime, FieldType.String, "to_char(\"x\" AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')")]
    public void Cast_using_expressions(FieldType from, FieldType to, string expected)
    {
        var old = AlterFixtures.OldField("x", from);
        var @new = AlterFixtures.NewField("x", to);
        Assert.Equal(ConversionKind.Cast, Conversions.Classify(old, @new).Kind);
        Assert.Equal(expected, PostgreSqlConversions.Using(old, @new, "\"x\""));

        var sql = Render(AlterFixtures.Alter(AlterFixtures.Product(@new), "s", [AlterFixtures.Change(old, @new)]));
        var type = to == FieldType.String ? "text COLLATE \"C\"" : "numeric(15,2)";
        Assert.Equal($"-- s\nALTER TABLE \"catalogue_product\" ALTER COLUMN \"x\" TYPE {type} USING {expected};\n", sql);
    }

    [Fact]
    public void Decimal_widening_casts_and_review_kinds_are_refused_by_the_using_table()
    {
        var old = AlterFixtures.OldField("price", FieldType.Decimal, precision: 12, scale: 2);
        var wider = AlterFixtures.NewField("price", FieldType.Decimal, precision: 14, scale: 3);
        Assert.Equal("\"price\"::numeric(14,3)", PostgreSqlConversions.Using(old, wider, "\"price\""));
        Assert.Throws<NotSupportedException>(() =>
            PostgreSqlConversions.Using(AlterFixtures.OldField("x", FieldType.String), AlterFixtures.NewField("x", FieldType.Int), "\"x\""));
    }

    [Fact]
    public void Dropped_column_and_unique_only_change()
    {
        var entity = AlterFixtures.Product(AlterFixtures.NewField("sku", FieldType.String));
        var op = AlterFixtures.Alter(entity, "Catalogue.Product: drop ean (data lost); not unique sku",
            [new DropColumn(AlterFixtures.OldField("ean", FieldType.String, required: false))],
            dropped: ["ux_catalogue_product_sku"]);
        Assert.Equal(
            "-- Catalogue.Product: drop ean (data lost); not unique sku\nDROP INDEX \"ux_catalogue_product_sku\";\n\n"
            + "ALTER TABLE \"catalogue_product\" DROP COLUMN \"ean\";\n", Render(op));
    }

    [Fact]
    public void Storage_neutral_change_renders_only_the_summary()
    {
        var old = AlterFixtures.OldField("status", FieldType.Enum);
        var entity = AlterFixtures.Product(AlterFixtures.NewField("status", FieldType.String));
        Assert.Equal("-- s\n", Render(AlterFixtures.Alter(entity, "s", [AlterFixtures.Change(old, entity.Fields[^1])])));
    }
}
