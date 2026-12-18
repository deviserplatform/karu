using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>
/// Code-built fixtures for the add-sqlserver-migrations alter tests (design D2, D3, D4): the SQL Server twin of the
/// PostgreSQL <c>AlterFixtures</c>. <see cref="OldField"/> builds a field the way the diff rebuilds it from a snapshot column
/// (label <c>new Label(name, name)</c>, no enum values, no min/max/default). <see cref="SampleProductOld"/> and
/// <see cref="SampleProductNew"/> with <see cref="AlterProduct"/> are the operations of the golden
/// <c>golden/alter_product.sqlserver.sql</c>; <see cref="AlterCustomersOld"/> and <see cref="AlterCustomersNew"/> are those of
/// <c>golden/alter_customers.sqlserver.sql</c>.
/// </summary>
internal static class SqlServerAlterFixtures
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

    /// <summary>The sample's Catalogue.Product fields as rebuilt from its snapshot (the old side).</summary>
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

    /// <summary>The new Product: <c>name</c> unique, <c>price</c> 15,2, <c>warrantyMonths</c> renamed to <c>warrantyPeriod</c>,
    /// <c>status</c> enum to string, optional <c>ean</c> (max 13) appended last.</summary>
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

    /// <summary>The operation exactly as the diff of the two sample snapshots builds it (group 3 applies it on a server).</summary>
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
    public static string Render(SchemaOperation op) => new SqlServerProvider(null).Ddl.Render(op) + "\n";

    private static FieldDef Part(string name, bool required, decimal max) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", "Address", name), required: required, max: max);

    private static ValueObjectDef Address(bool region) => new("customers", "Address",
        [Part("line1", true, 120), Part("line2", false, 120), Part("city", true, 80), .. region ? [Part("region", false, 40)] : Array.Empty<FieldDef>()]);

    private static FieldDef Text(string entity, string name, bool required = true, bool unique = false) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", entity, name), required: required, unique: unique, max: 200);

    private static EntityDef Customer(ValueObjectDef address) => new("customers", "Customer",
        [Text("Customer", "number", unique: true), Text("Customer", "name"), FieldDef.ForValue("billing", Label.ForField("customers", "Customer", "billing"), address, true)],
        isAggregate: true,
        children: [new ChildCollectionDef("addresses", "Customers.CustomerAddress", new Label("customers.Customer.addresses", "Addresses"))]);

    private static EntityDef CustomerAddress(ValueObjectDef address, bool note) => new("customers", "CustomerAddress",
        [Text("CustomerAddress", "label"), FieldDef.ForValue("address", Label.ForField("customers", "CustomerAddress", "address"), address, true),
            .. note ? [Text("CustomerAddress", "note", required: false)] : Array.Empty<FieldDef>()],
        owner: new OwnerDef("Customers.Customer", "addresses"),
        ownerField: FieldDef.ForOwner("customers", "CustomerAddress", "Customer", new ReferenceTarget("Customers.Customer", "customers_customer")));

    /// <summary>Customer with its addresses, as the create script of the aggregate golden has it.</summary>
    public static EntityDef[] AlterCustomersOld() => [Customer(Address(false)), CustomerAddress(Address(false), false)];

    /// <summary>The same with an optional <c>region</c> part in <c>Address</c> and an optional <c>note</c> on CustomerAddress.</summary>
    public static EntityDef[] AlterCustomersNew() => [Customer(Address(true)), CustomerAddress(Address(true), true)];
}

/// <summary>sqlserver-dialect "Changed tables on SQL Server" and "SQL Server conversions keep SQLite's stored values": the
/// rendered scripts, without a server (design D2, D3, D4). Mirrors the PostgreSQL <c>AlterDdlTests</c>.</summary>
public class AlterDdlTests
{
    private const string T = "\"catalogue_product\"";
    private const string Text = "nvarchar(max) COLLATE Latin1_General_100_BIN2";

    private static string Render(SchemaOperation op) => SqlServerAlterFixtures.Render(op);

    /// <summary>The blocks of a render: the summary comment with the first statement, then each statement, each with its GO.</summary>
    private static List<string> Statements(string sql) => [.. sql.Split("\n\n").Select(s => s.Trim())];

    /// <summary>A statement with the GO line that follows it.</summary>
    private static string Go(string statement) => statement + "\nGO";

    private static void AssertEveryStatementIsFollowedByGo(string sql)
    {
        Assert.EndsWith("\nGO\n", sql);
        foreach (var block in Statements(sql)) Assert.EndsWith("\nGO", block);
        var lines = sql.TrimEnd('\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].EndsWith(';')) Assert.Equal("GO", lines[i + 1]);
    }

    [Fact]
    public void Alter_ddl_for_product_matches_golden_byte_for_byte_without_a_server()
    {
        var op = SqlServerAlterFixtures.AlterProduct();
        Assert.Equal(new Conversion(ConversionKind.Cast), ((AlterColumn)op.Columns[0]).Conversion);
        Assert.Equal(new Conversion(ConversionKind.Same), ((AlterColumn)op.Columns[1]).Conversion);
        Assert.Equal(new Conversion(ConversionKind.Same), ((AlterColumn)op.Columns[2]).Conversion);
        Assert.Equal(new FillNull(), ((AddColumn)op.Columns[3]).Fill);

        var actual = Render(op);
        AssertGolden("alter_product.sqlserver.sql", actual);
        Assert.StartsWith("-- " + SqlServerAlterFixtures.AlterProductSummary + "\n", actual);
        Assert.Equal(
        [
            "-- " + SqlServerAlterFixtures.AlterProductSummary + "\n" + Go("EXEC sp_rename N'[catalogue_product].[warranty_months]', N'warranty_period', N'COLUMN';"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"price\" decimal(15,2) NOT NULL;"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"status\" {Text} NOT NULL;"), // D4: enum to string restates the column
            Go($"ALTER TABLE {T} ALTER COLUMN \"name\" nvarchar(850) COLLATE Latin1_General_100_BIN2 NOT NULL;"), // D2: unique flip resizes
            Go($"ALTER TABLE {T} ADD \"ean\" nvarchar(13) COLLATE Latin1_General_100_BIN2 NULL;"),
            Go($"CREATE UNIQUE INDEX \"ux_catalogue_product_name\" ON {T} (\"name\") WHERE \"deleted_at\" IS NULL;"),
        ], Statements(actual));
        AssertEveryStatementIsFollowedByGo(actual);
    }

    [Fact]
    public void Alter_ddl_for_customers_matches_golden_byte_for_byte_without_a_server()
    {
        using var p = new SqlServerProvider(null);
        var folder = Path.Combine(Path.GetTempPath(), $"karu-ssalter-{Guid.NewGuid():N}", "sqlserver"); // never created: no scripts yet
        var plan = ScriptWriter.Plan(p, folder, ModelSnapshot.From(SqlServerAlterFixtures.AlterCustomersOld()),
            ModelSnapshot.From(SqlServerAlterFixtures.AlterCustomersNew()), "alter_customers");
        Assert.Empty(plan.Unsupported);
        var script = Assert.IsType<GeneratedScript>(plan.Script);
        AssertGolden("alter_customers.sqlserver.sql", script.Content);
        Assert.StartsWith("-- Generated by karu migrations add from model diff: alter Customers.Customer, Customers.CustomerAddress\n", script.Content);
        Assert.Contains("ALTER TABLE \"customers_customer\" ADD \"billing_region\" nvarchar(40) COLLATE Latin1_General_100_BIN2 NULL;\nGO", script.Content);
        Assert.Contains("ALTER TABLE \"customers_customer_address\" ADD \"note\" nvarchar(200) COLLATE Latin1_General_100_BIN2 NULL;\nGO", script.Content);
        Assert.EndsWith("\nGO\n", script.Content);
    }

    [Fact]
    public void Statement_order_is_D2s_whatever_the_column_list_order()
    {
        var old = SqlServerAlterFixtures.OldField("legacy", FieldType.String, required: false, unique: true);
        var keep = SqlServerAlterFixtures.OldField("name", FieldType.String);
        var renamedOld = SqlServerAlterFixtures.OldField("warrantyMonths", FieldType.Int);
        var entity = SqlServerAlterFixtures.Product(
            SqlServerAlterFixtures.NewField("name", FieldType.String, required: false),
            SqlServerAlterFixtures.NewField("warrantyPeriod", FieldType.Int, renamedFrom: "warrantyMonths"),
            SqlServerAlterFixtures.NewField("ean", FieldType.String, required: false, unique: true));
        var f = entity.Fields.ToDictionary(x => x.Name);
        var op = SqlServerAlterFixtures.Alter(entity, "s",
            [SqlServerAlterFixtures.Add(f["ean"]), SqlServerAlterFixtures.Change(keep, f["name"]), new DropColumn(old),
             SqlServerAlterFixtures.Change(renamedOld, f["warrantyPeriod"])],
            dropped: ["ux_catalogue_product_legacy"], created: [new CreateUniqueIndex(SqlServerAlterFixtures.Table, "ean")]);

        var sql = Render(op);
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ux_catalogue_product_legacy\" ON {T};"),
            Go($"ALTER TABLE {T} DROP COLUMN \"legacy\";"),
            Go("EXEC sp_rename N'[catalogue_product].[warranty_months]', N'warranty_period', N'COLUMN';"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"name\" {Text} NULL;"),
            Go($"ALTER TABLE {T} ADD \"ean\" nvarchar(850) COLLATE Latin1_General_100_BIN2 NULL;"),
            Go($"CREATE UNIQUE INDEX \"ux_catalogue_product_ean\" ON {T} (\"ean\") WHERE \"deleted_at\" IS NULL;"),
        ], Statements(sql));
        AssertEveryStatementIsFollowedByGo(sql);
    }

    [Fact]
    public void Reference_column_renamed_renames_column_index_and_constraint()
    {
        var old = SqlServerAlterFixtures.OldField("brand", FieldType.Ref, target: "Brand");
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewRef("maker", "Brand", renamedFrom: "brand"));
        var change = SqlServerAlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(ConversionKind.Same, change.Conversion.Kind);
        Assert.True(change.IsRename);
        var op = SqlServerAlterFixtures.Alter(entity, "Catalogue.Product: rename brand to maker", [change],
            renamed: [("ix_catalogue_product_brand_id", "ix_catalogue_product_maker_id")]);

        var sql = Render(op);
        Assert.Equal(
        [
            "-- Catalogue.Product: rename brand to maker\n" + Go("EXEC sp_rename N'[catalogue_product].[brand_id]', N'maker_id', N'COLUMN';"),
            Go("EXEC sp_rename N'[catalogue_product].[ix_catalogue_product_brand_id]', N'ix_catalogue_product_maker_id', N'INDEX';"),
            Go("EXEC sp_rename N'[fk_catalogue_product_brand_id]', N'fk_catalogue_product_maker_id', N'OBJECT';"),
        ], Statements(sql));
        AssertEveryStatementIsFollowedByGo(sql);
    }

    [Fact]
    public void Review_conversion_shape_enum_category_to_ref_category_id()
    {
        var old = SqlServerAlterFixtures.OldField("category", FieldType.Enum);
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewRef("category", "Category"));
        var change = SqlServerAlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(new Conversion(ConversionKind.Review, "enum to ref"), change.Conversion);
        var op = SqlServerAlterFixtures.Alter(entity, "Catalogue.Product: change category (enum to ref)", [change],
            created: [new CreateIndex(SqlServerAlterFixtures.Table, "category_id")]);

        var sql = Render(op);
        Assert.Equal(
        [
            "-- Catalogue.Product: change category (enum to ref)\n" + Go($"ALTER TABLE {T} ADD \"category_id\" bigint NULL;"),
            Go($"UPDATE {T} SET \"category_id\" = karu_review(N'Catalogue.Product.category: enum to ref', \"category\");"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"category_id\" bigint NOT NULL;"),
            Go($"ALTER TABLE {T} DROP COLUMN \"category\";"),
            Go($"ALTER TABLE {T} ADD CONSTRAINT \"fk_catalogue_product_category_id\" FOREIGN KEY (\"category_id\") REFERENCES \"catalogue_category\" (\"id\");"),
            Go($"CREATE INDEX \"ix_catalogue_product_category_id\" ON {T} (\"category_id\");"),
        ], Statements(sql));
        Assert.Equal([Array.FindIndex(sql.Split('\n'), l => l.StartsWith("UPDATE", StringComparison.Ordinal)) + 1], ReviewPlaceholder.Find(sql));
        AssertEveryStatementIsFollowedByGo(sql);
    }

    [Fact]
    public void Same_name_review_uses_karu_new_column_and_renames_it()
    {
        var old = SqlServerAlterFixtures.OldField("code", FieldType.String, required: false);
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("code", FieldType.Int, required: false));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(old, entity.Fields[^1])]);

        Assert.Equal(
        [
            "-- s\n" + Go($"ALTER TABLE {T} ADD \"karu_new_code\" int NULL;"),
            Go($"UPDATE {T} SET \"karu_new_code\" = karu_review(N'Catalogue.Product.code: string to int', \"code\");"),
            Go($"ALTER TABLE {T} DROP COLUMN \"code\";"),
            Go("EXEC sp_rename N'[catalogue_product].[karu_new_code]', N'code', N'COLUMN';"),
        ], Statements(Render(op)));
    }

    [Fact]
    public void Same_name_reference_review_drops_the_foreign_key_and_adds_it_back_after_the_rename()
    {
        var old = SqlServerAlterFixtures.OldField("brand", FieldType.Ref, target: "Brand");
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewRef("brand", "Supplier"));
        var change = SqlServerAlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(new Conversion(ConversionKind.Review, "ref Catalogue.Brand to ref Catalogue.Supplier"), change.Conversion);
        var op = SqlServerAlterFixtures.Alter(entity, "s", [change], dropped: ["ix_catalogue_product_brand_id"],
            created: [new CreateIndex(SqlServerAlterFixtures.Table, "brand_id")]);

        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ix_catalogue_product_brand_id\" ON {T};"),
            Go($"ALTER TABLE {T} DROP CONSTRAINT \"fk_catalogue_product_brand_id\";"),
            Go($"ALTER TABLE {T} ADD \"karu_new_brand_id\" bigint NULL;"),
            Go($"UPDATE {T} SET \"karu_new_brand_id\" = karu_review(N'Catalogue.Product.brand: ref Catalogue.Brand to ref Catalogue.Supplier', \"brand_id\");"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"karu_new_brand_id\" bigint NOT NULL;"),
            Go($"ALTER TABLE {T} DROP COLUMN \"brand_id\";"),
            Go("EXEC sp_rename N'[catalogue_product].[karu_new_brand_id]', N'brand_id', N'COLUMN';"),
            Go($"ALTER TABLE {T} ADD CONSTRAINT \"fk_catalogue_product_brand_id\" FOREIGN KEY (\"brand_id\") REFERENCES \"catalogue_supplier\" (\"id\");"),
            Go($"CREATE INDEX \"ix_catalogue_product_brand_id\" ON {T} (\"brand_id\");"),
        ], Statements(Render(op)));
    }

    [Fact]
    public void Added_columns_fill_existing_rows_then_set_not_null_and_references_get_their_constraint_after()
    {
        var entity = SqlServerAlterFixtures.Product(
            SqlServerAlterFixtures.NewField("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A"),
            SqlServerAlterFixtures.NewField("ean", FieldType.String),
            SqlServerAlterFixtures.NewRef("supplier", "Brand", required: false));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [.. entity.Fields.Skip(2).Select(SqlServerAlterFixtures.Add)],
            created: [new CreateIndex(SqlServerAlterFixtures.Table, "supplier_id")]);

        var sql = Render(op);
        Assert.Equal(
        [
            "-- s\n" + Go($"ALTER TABLE {T} ADD \"grade\" {Text} NULL;"),
            Go($"UPDATE {T} SET \"grade\" = N'A';"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"grade\" {Text} NOT NULL;"),
            Go($"ALTER TABLE {T} ADD \"ean\" {Text} NULL;"),
            Go($"UPDATE {T} SET \"ean\" = karu_review(N'Catalogue.Product.ean: value for existing rows');"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"ean\" {Text} NOT NULL;"),
            Go($"ALTER TABLE {T} ADD \"supplier_id\" bigint NULL;"),
            Go($"ALTER TABLE {T} ADD CONSTRAINT \"fk_catalogue_product_supplier_id\" FOREIGN KEY (\"supplier_id\") REFERENCES \"catalogue_brand\" (\"id\");"),
            Go($"CREATE INDEX \"ix_catalogue_product_supplier_id\" ON {T} (\"supplier_id\");"),
        ], Statements(sql));
        Assert.DoesNotContain("DEFAULT", sql);
        Assert.DoesNotContain("REFERENCES \"catalogue_brand\" (\"id\"),", sql);
    }

    [Fact]
    public void Enum_values_with_a_quote_are_written_as_unicode_literals_with_the_quote_doubled()
    {
        var entity = SqlServerAlterFixtures.Product(
            SqlServerAlterFixtures.NewField("grade", FieldType.Enum, values: ["O'Neil", "B"], defaultValue: "O'Neil"));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Add(entity.Fields[^1])]);
        Assert.Contains($"UPDATE {T} SET \"grade\" = N'O''Neil';\nGO", Render(op));
    }

    [Fact]
    public void Optional_to_required_fills_enum_default_and_restates_the_column_as_not_null()
    {
        var entity = SqlServerAlterFixtures.Product(
            SqlServerAlterFixtures.NewField("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A"),
            SqlServerAlterFixtures.NewField("ean", FieldType.String));
        var op = SqlServerAlterFixtures.Alter(entity, "s",
        [
            SqlServerAlterFixtures.Change(SqlServerAlterFixtures.OldField("grade", FieldType.Enum, required: false), entity.Fields[2]),
            SqlServerAlterFixtures.Change(SqlServerAlterFixtures.OldField("ean", FieldType.String, required: false), entity.Fields[3]),
        ]);

        Assert.Equal(
        [
            "-- s\n" + Go($"UPDATE {T} SET \"grade\" = N'A' WHERE \"grade\" IS NULL;"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"grade\" {Text} NOT NULL;"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"ean\" {Text} NOT NULL;"),
        ], Statements(Render(op)));
    }

    [Fact]
    public void Required_to_optional_restates_the_column_as_NULL()
    {
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("price", FieldType.Decimal, required: false, precision: 12, scale: 2));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(
            SqlServerAlterFixtures.OldField("price", FieldType.Decimal, precision: 12, scale: 2), entity.Fields[^1])]);
        Assert.Equal("-- s\n" + Go($"ALTER TABLE {T} ALTER COLUMN \"price\" decimal(12,2) NULL;") + "\n", Render(op));
    }

    [Theory]
    [InlineData(FieldType.Int, "CONVERT(nvarchar(max), \"x\")")]
    [InlineData(FieldType.Decimal, "CONVERT(nvarchar(max), \"x\")")]
    [InlineData(FieldType.Bool, "CASE \"x\" WHEN 1 THEN N'true' WHEN 0 THEN N'false' END")]
    [InlineData(FieldType.Date, "CONVERT(nvarchar(10), \"x\", 23)")]
    [InlineData(FieldType.DateTime, "CONVERT(nvarchar(23), CAST(SWITCHOFFSET(\"x\", '+00:00') AS datetime2(3)), 121)")]
    public void Cast_expressions_to_string_are_written_into_a_replacement_column(FieldType from, string expected)
    {
        var old = SqlServerAlterFixtures.OldField("x", from);
        var @new = SqlServerAlterFixtures.NewField("x", FieldType.String);
        Assert.Equal(ConversionKind.Cast, Conversions.Classify(old, @new).Kind);
        Assert.Equal(expected, SqlServerConversions.Expression(old, @new, "\"x\""));

        Assert.Equal(
        [
            "-- s\n" + Go($"ALTER TABLE {T} ADD \"karu_new_x\" {Text} NULL;"),
            Go($"UPDATE {T} SET \"karu_new_x\" = {expected};"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"karu_new_x\" {Text} NOT NULL;"),
            Go($"ALTER TABLE {T} DROP COLUMN \"x\";"),
            Go("EXEC sp_rename N'[catalogue_product].[karu_new_x]', N'x', N'COLUMN';"),
        ], Statements(Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(@new), "s", [SqlServerAlterFixtures.Change(old, @new)]))));
    }

    [Fact]
    public void An_optional_column_converted_to_string_adds_no_not_null()
    {
        var old = SqlServerAlterFixtures.OldField("flag", FieldType.Bool, required: false);
        var @new = SqlServerAlterFixtures.NewField("flag", FieldType.String, required: false, max: 5);
        Assert.Equal(
        [
            "-- s\n" + Go($"ALTER TABLE {T} ADD \"karu_new_flag\" nvarchar(5) COLLATE Latin1_General_100_BIN2 NULL;"),
            Go($"UPDATE {T} SET \"karu_new_flag\" = CASE \"flag\" WHEN 1 THEN N'true' WHEN 0 THEN N'false' END;"),
            Go($"ALTER TABLE {T} DROP COLUMN \"flag\";"),
            Go("EXEC sp_rename N'[catalogue_product].[karu_new_flag]', N'flag', N'COLUMN';"),
        ], Statements(Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(@new), "s", [SqlServerAlterFixtures.Change(old, @new)]))));
    }

    [Fact]
    public void A_converted_and_renamed_column_is_added_under_its_new_name_instead_of_karu_new()
    {
        var old = SqlServerAlterFixtures.OldField("done", FieldType.Bool);
        var @new = SqlServerAlterFixtures.NewField("state", FieldType.String, renamedFrom: "done");
        var change = SqlServerAlterFixtures.Change(old, @new);
        Assert.True(change.IsRename);
        Assert.Equal(
        [
            "-- s\n" + Go($"ALTER TABLE {T} ADD \"state\" {Text} NULL;"),
            Go($"UPDATE {T} SET \"state\" = CASE \"done\" WHEN 1 THEN N'true' WHEN 0 THEN N'false' END;"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"state\" {Text} NOT NULL;"),
            Go($"ALTER TABLE {T} DROP COLUMN \"done\";"),
        ], Statements(Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(@new), "s", [change]))));
    }

    [Theory]
    [InlineData(FieldType.Int, 12, 2)]
    [InlineData(FieldType.Decimal, 12, 2)]
    public void Conversion_to_decimal_is_one_ALTER_COLUMN_and_has_no_expression(FieldType from, int oldPrecision, int oldScale)
    {
        var old = SqlServerAlterFixtures.OldField("x", from, precision: oldPrecision, scale: oldScale);
        var @new = SqlServerAlterFixtures.NewField("x", FieldType.Decimal, precision: 15, scale: 3);
        Assert.Equal(ConversionKind.Cast, Conversions.Classify(old, @new).Kind);
        Assert.Throws<NotSupportedException>(() => SqlServerConversions.Expression(old, @new, "\"x\""));
        Assert.Equal($"-- s\n{Go($"ALTER TABLE {T} ALTER COLUMN \"x\" decimal(15,3) NOT NULL;")}\n",
            Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(@new), "s", [SqlServerAlterFixtures.Change(old, @new)])));
    }

    [Fact]
    public void Int_made_decimal_and_required_in_one_change_is_altered_nullable_first_then_not_null()
    {
        var old = SqlServerAlterFixtures.OldField("months", FieldType.Int, required: false);
        var @new = SqlServerAlterFixtures.NewField("months", FieldType.Decimal, precision: 10, scale: 2);
        Assert.Equal(
        [
            "-- s\n" + Go($"ALTER TABLE {T} ALTER COLUMN \"months\" decimal(10,2) NULL;"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"months\" decimal(10,2) NOT NULL;"),
        ], Statements(Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(@new), "s", [SqlServerAlterFixtures.Change(old, @new)]))));

        var optional = SqlServerAlterFixtures.NewField("months", FieldType.Decimal, required: false, precision: 10, scale: 2);
        Assert.Equal($"-- s\n{Go($"ALTER TABLE {T} ALTER COLUMN \"months\" decimal(10,2) NULL;")}\n", Render(SqlServerAlterFixtures.Alter(
            SqlServerAlterFixtures.Product(optional), "s", [SqlServerAlterFixtures.Change(SqlServerAlterFixtures.OldField("months", FieldType.Int), optional)])));
    }

    [Fact]
    public void Decimal_widening_and_review_kinds_are_refused_by_the_expression_table()
    {
        var old = SqlServerAlterFixtures.OldField("price", FieldType.Decimal, precision: 12, scale: 2);
        var wider = SqlServerAlterFixtures.NewField("price", FieldType.Decimal, precision: 14, scale: 3);
        Assert.Throws<NotSupportedException>(() => SqlServerConversions.Expression(old, wider, "\"price\""));
        Assert.Throws<NotSupportedException>(() => SqlServerConversions.Expression(
            SqlServerAlterFixtures.OldField("x", FieldType.String), SqlServerAlterFixtures.NewField("x", FieldType.Int), "\"x\""));
        Assert.Throws<NotSupportedException>(() => SqlServerConversions.Expression(
            SqlServerAlterFixtures.OldField("x", FieldType.Enum), SqlServerAlterFixtures.NewField("x", FieldType.String), "\"x\""));
        Assert.Throws<NotSupportedException>(() => SqlServerConversions.Expression(
            SqlServerAlterFixtures.OldField("x", FieldType.Int), SqlServerAlterFixtures.NewField("x", FieldType.Date), "\"x\""));
    }

    [Fact]
    public void Dropped_column_and_unique_only_change()
    {
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("sku", FieldType.String));
        var op = SqlServerAlterFixtures.Alter(entity, "Catalogue.Product: drop ean (data lost); not unique sku",
            [new DropColumn(SqlServerAlterFixtures.OldField("ean", FieldType.String, required: false))],
            dropped: ["ux_catalogue_product_sku"]);
        Assert.Equal(
            "-- Catalogue.Product: drop ean (data lost); not unique sku\n" + Go($"DROP INDEX \"ux_catalogue_product_sku\" ON {T};")
            + "\n\n" + Go($"ALTER TABLE {T} DROP COLUMN \"ean\";")
            + "\n\n" + Go($"ALTER TABLE {T} ALTER COLUMN \"sku\" {Text} NOT NULL;") + "\n", Render(op));
    }

    [Fact]
    public void A_unique_flip_on_a_string_without_max_restates_the_column_before_the_index_is_created()
    {
        // nvarchar(max) cannot be indexed (error 1919): the column becomes nvarchar(850) first.
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("sku", FieldType.String, unique: true));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [], created: [new CreateUniqueIndex(SqlServerAlterFixtures.Table, "sku")]);
        Assert.Equal(
        [
            "-- s\n" + Go($"ALTER TABLE {T} ALTER COLUMN \"sku\" nvarchar(850) COLLATE Latin1_General_100_BIN2 NOT NULL;"),
            Go($"CREATE UNIQUE INDEX \"ux_catalogue_product_sku\" ON {T} (\"sku\") WHERE \"deleted_at\" IS NULL;"),
        ], Statements(Render(op)));
    }

    [Fact]
    public void A_unique_flip_on_a_string_with_max_writes_no_column_statement()
    {
        // nvarchar(32) either way.
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("sku", FieldType.String, unique: true, max: 32));
        var created = SqlServerAlterFixtures.Alter(entity, "s", [], created: [new CreateUniqueIndex(SqlServerAlterFixtures.Table, "sku")]);
        Assert.DoesNotContain("ALTER COLUMN", Render(created));

        var plain = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("sku", FieldType.String, max: 32));
        var dropped = SqlServerAlterFixtures.Alter(plain, "s", [], dropped: ["ux_catalogue_product_sku"]);
        Assert.Equal("-- s\n" + Go($"DROP INDEX \"ux_catalogue_product_sku\" ON {T};") + "\n", Render(dropped));
    }

    [Fact]
    public void A_renamed_string_without_max_that_loses_unique_is_restated_under_its_new_name()
    {
        var old = SqlServerAlterFixtures.OldField("sku", FieldType.String, unique: true);
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("code", FieldType.String, renamedFrom: "sku"));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(old, entity.Fields[^1])],
            dropped: ["ux_catalogue_product_sku"]);
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ux_catalogue_product_sku\" ON {T};"),
            Go($"EXEC sp_rename N'[catalogue_product].[sku]', N'code', N'COLUMN';"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"code\" {Text} NOT NULL;"),
        ], Statements(Render(op)));
    }

    [Fact]
    public void A_dropped_reference_column_drops_its_foreign_key_and_index_first()
    {
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("sku", FieldType.String, max: 32));
        var op = SqlServerAlterFixtures.Alter(entity, "s",
            [new DropColumn(SqlServerAlterFixtures.OldField("brand", FieldType.Ref, target: "Brand"))]);
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ix_catalogue_product_brand_id\" ON {T};"),
            Go($"ALTER TABLE {T} DROP CONSTRAINT \"fk_catalogue_product_brand_id\";"),
            Go($"ALTER TABLE {T} DROP COLUMN \"brand_id\";"),
        ], Statements(Render(op)));

        var already = SqlServerAlterFixtures.Alter(entity, "s",
            [new DropColumn(SqlServerAlterFixtures.OldField("brand", FieldType.Ref, target: "Brand"))], dropped: ["ix_catalogue_product_brand_id"]);
        Assert.Equal(1, Render(already).Split("DROP INDEX").Length - 1); // a name in DroppedIndexes is dropped once
    }

    [Fact]
    public void Storage_neutral_change_renders_only_the_summary()
    {
        var old = SqlServerAlterFixtures.OldField("status", FieldType.Enum);
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("status", FieldType.Enum, values: ["A", "B"]));
        var change = SqlServerAlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(ConversionKind.Same, change.Conversion.Kind);
        Assert.Equal("-- s\n", Render(SqlServerAlterFixtures.Alter(entity, "s", [change])));
    }

    [Fact]
    public void A_held_unique_index_is_dropped_before_a_required_change_and_created_again_after_it()
    {
        var old = SqlServerAlterFixtures.OldField("sku", FieldType.String, required: false, unique: true);
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("sku", FieldType.String, unique: true, max: 32));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(old, entity.Fields[^1])]);
        var sql = Render(op);
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ux_catalogue_product_sku\" ON {T};"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"sku\" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL;"),
            Go($"CREATE UNIQUE INDEX \"ux_catalogue_product_sku\" ON {T} (\"sku\") WHERE \"deleted_at\" IS NULL;"),
        ], Statements(sql));

        // CreatedIndexes already creates it: written once.
        var created = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(old, entity.Fields[^1])],
            created: [new CreateUniqueIndex(SqlServerAlterFixtures.Table, "sku")]);
        Assert.Equal(sql, Render(created));
    }

    [Fact]
    public void A_held_unique_index_that_the_new_field_no_longer_wants_is_not_created_again()
    {
        var old = SqlServerAlterFixtures.OldField("sku", FieldType.String, required: false, unique: true);
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("sku", FieldType.String));
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ux_catalogue_product_sku\" ON {T};"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"sku\" {Text} NOT NULL;"),
        ], Statements(Render(SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(old, entity.Fields[^1])]))));
    }

    [Fact]
    public void A_held_unique_index_of_a_renamed_column_is_created_again_under_the_new_name_not_renamed()
    {
        var old = SqlServerAlterFixtures.OldField("sku", FieldType.String, required: false, unique: true);
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewField("code", FieldType.String, unique: true, max: 32, renamedFrom: "sku"));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(old, entity.Fields[^1])],
            renamed: [("ux_catalogue_product_sku", "ux_catalogue_product_code")]);
        var sql = Render(op);
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ux_catalogue_product_sku\" ON {T};"),
            Go("EXEC sp_rename N'[catalogue_product].[sku]', N'code', N'COLUMN';"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"code\" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL;"),
            Go($"CREATE UNIQUE INDEX \"ux_catalogue_product_code\" ON {T} (\"code\") WHERE \"deleted_at\" IS NULL;"),
        ], Statements(sql));
        Assert.DoesNotContain("'INDEX'", sql);
    }

    [Fact]
    public void A_held_foreign_key_and_index_surround_a_reference_made_required()
    {
        var old = SqlServerAlterFixtures.OldField("brand", FieldType.Ref, required: false, target: "Brand");
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewRef("brand", "Brand"));
        var change = SqlServerAlterFixtures.Change(old, entity.Fields[^1]);
        Assert.Equal(ConversionKind.Same, change.Conversion.Kind);
        var sql = Render(SqlServerAlterFixtures.Alter(entity, "s", [change]));
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ix_catalogue_product_brand_id\" ON {T};"),
            Go($"ALTER TABLE {T} DROP CONSTRAINT \"fk_catalogue_product_brand_id\";"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"brand_id\" bigint NOT NULL;"),
            Go($"ALTER TABLE {T} ADD CONSTRAINT \"fk_catalogue_product_brand_id\" FOREIGN KEY (\"brand_id\") REFERENCES \"catalogue_brand\" (\"id\");"),
            Go($"CREATE INDEX \"ix_catalogue_product_brand_id\" ON {T} (\"brand_id\");"),
        ], Statements(sql));
        AssertEveryStatementIsFollowedByGo(sql);
    }

    [Fact]
    public void A_reference_made_required_and_renamed_drops_and_adds_back_both_under_their_own_names()
    {
        var old = SqlServerAlterFixtures.OldField("brand", FieldType.Ref, required: false, target: "Brand");
        var entity = SqlServerAlterFixtures.Product(SqlServerAlterFixtures.NewRef("maker", "Brand", renamedFrom: "brand"));
        var op = SqlServerAlterFixtures.Alter(entity, "s", [SqlServerAlterFixtures.Change(old, entity.Fields[^1])],
            renamed: [("ix_catalogue_product_brand_id", "ix_catalogue_product_maker_id")]);
        Assert.Equal(
        [
            "-- s\n" + Go($"DROP INDEX \"ix_catalogue_product_brand_id\" ON {T};"),
            Go($"ALTER TABLE {T} DROP CONSTRAINT \"fk_catalogue_product_brand_id\";"),
            Go("EXEC sp_rename N'[catalogue_product].[brand_id]', N'maker_id', N'COLUMN';"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"maker_id\" bigint NOT NULL;"),
            Go($"ALTER TABLE {T} ADD CONSTRAINT \"fk_catalogue_product_maker_id\" FOREIGN KEY (\"maker_id\") REFERENCES \"catalogue_brand\" (\"id\");"),
            Go($"CREATE INDEX \"ix_catalogue_product_maker_id\" ON {T} (\"maker_id\");"),
        ], Statements(Render(op)));
    }

    [Fact]
    public void String_and_enum_swapped_restate_the_column_so_a_later_index_can_use_it()
    {
        var str = SqlServerAlterFixtures.OldField("kind", FieldType.String);
        var enumeration = SqlServerAlterFixtures.NewField("kind", FieldType.Enum, values: ["A", "B"]);
        var toEnum = SqlServerAlterFixtures.Change(str, enumeration);
        Assert.Equal(ConversionKind.Same, toEnum.Conversion.Kind);
        Assert.Equal($"-- s\n{Go($"ALTER TABLE {T} ALTER COLUMN \"kind\" {Text} NOT NULL;")}\n",
            Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(enumeration), "s", [toEnum])));

        // enum to a bounded, optional string: the new size and NULL.
        var bounded = SqlServerAlterFixtures.NewField("kind", FieldType.String, required: false, max: 20);
        var toString = SqlServerAlterFixtures.Change(SqlServerAlterFixtures.OldField("kind", FieldType.Enum, required: false), bounded);
        Assert.Equal($"-- s\n{Go($"ALTER TABLE {T} ALTER COLUMN \"kind\" nvarchar(20) COLLATE Latin1_General_100_BIN2 NULL;")}\n",
            Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(bounded), "s", [toString])));
    }

    [Fact]
    public void A_renamed_string_to_enum_is_renamed_then_restated()
    {
        var old = SqlServerAlterFixtures.OldField("kind", FieldType.String);
        var enumeration = SqlServerAlterFixtures.NewField("type", FieldType.Enum, values: ["A", "B"], renamedFrom: "kind");
        Assert.Equal(
        [
            "-- s\n" + Go("EXEC sp_rename N'[catalogue_product].[kind]', N'type', N'COLUMN';"),
            Go($"ALTER TABLE {T} ALTER COLUMN \"type\" {Text} NOT NULL;"),
        ], Statements(Render(SqlServerAlterFixtures.Alter(SqlServerAlterFixtures.Product(enumeration), "s", [SqlServerAlterFixtures.Change(old, enumeration)]))));
    }

    [Fact]
    public void Rendering_an_alter_without_a_server_never_connects()
    {
        using var p = new SqlServerProvider(null);
        var sql = p.Ddl.Render(SqlServerAlterFixtures.AlterProduct());
        Assert.StartsWith("-- Catalogue.Product: ", sql);
        Assert.EndsWith("\nGO", sql);
    }
}
