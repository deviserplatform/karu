using System.Data.Common;
using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Data.SqlServer.Tests.Migrations;
using Karu.Metamodel;
using F = Karu.Data.SqlServer.Tests.SqlServerAlterFixtures;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Generated SQL Server ALTER scripts applied with <see cref="MigrationRunner"/> on a <see cref="TestDb"/> per test
/// (sqlserver-dialect "Changed tables on SQL Server" and "SQL Server conversions keep SQLite's stored values"). Each test
/// writes <c>0001_create.sql</c> from the old entities, applies it, inserts rows, then writes and applies
/// <c>0002_alter_product.sql</c> rendered from a code-built <see cref="AlterTable"/>.</summary>
public class AlterExecutionTests
{
    private const string Header = "-- test script\n\n";

    private static string Script(IEnumerable<SchemaOperation> ops, SqlServerProvider p) =>
        Header + string.Join("\n\n", ops.Select(p.Ddl.Render)) + "\n";

    /// <summary>Applies 0001 (create <paramref name="oldEntities"/>), runs <paramref name="seed"/>, then applies 0002 with <paramref name="alter"/>.</summary>
    private static MigrationResult Migrate(SqlServerAlterWorkspace ws, EntityDef[] oldEntities, string seed, AlterTable alter)
    {
        ws.AddScript("0001_create.sql", Script(oldEntities.SelectMany(SchemaOperation.ForNewEntity), ws.Provider));
        var first = new MigrationRunner(ws.Provider).Migrate(ws.Dir);
        Assert.True(first.Succeeded, first.Failure?.Message);
        using (var c = ws.Db.Open()) c.Execute(seed);
        ws.AddScript("0002_alter_product.sql", Script([alter], ws.Provider));
        return new MigrationRunner(ws.Provider).Migrate(ws.Dir);
    }

    private static DbConnection Open(SqlServerAlterWorkspace ws) => ws.Db.Open();

    private static bool IsNullable(DbConnection c, string column) => c.ExecuteScalar<bool>(
        "SELECT is_nullable FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = @column", new { column });

    private static bool HasColumn(DbConnection c, string column) => c.ExecuteScalar<int>(
        "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = @column", new { column }) == 1;

    private static string Type(DbConnection c, string column) => c.ExecuteScalar<string>(
        "SELECT TYPE_NAME(user_type_id) FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = @column", new { column })!;

    [DbFact]
    public void Int_to_decimal()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewField("warrantyMonths", FieldType.Int));
        var entity = F.Product(F.NewField("warrantyMonths", FieldType.Decimal));
        var alter = F.Alter(entity, "Catalogue.Product: change warrantyMonths (int to decimal)",
            [F.Change(F.OldField("warrantyMonths", FieldType.Int), entity.Fields[^1])]);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (warranty_months) VALUES (12), (24)", alter);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(["12.00", "24.00"], c.Query<string>("SELECT CAST(warranty_months AS varchar(40)) FROM catalogue_product ORDER BY id"));
        Assert.Equal([12.00m, 24.00m], c.Query<decimal>("SELECT warranty_months FROM catalogue_product ORDER BY id"));
        Assert.Equal("decimal", Type(c, "warranty_months"));
        Assert.False(IsNullable(c, "warranty_months"));
    }

    [DbFact]
    public void Converted_to_string_stores_the_same_text_as_SQLite_whatever_the_offset()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(
            F.NewField("flag", FieldType.Bool, required: false),
            F.NewField("amount", FieldType.Decimal, required: false, precision: 12, scale: 2),
            F.NewField("stamp", FieldType.DateTime, required: false),
            F.NewField("born", FieldType.Date, required: false),
            F.NewField("qty", FieldType.Int, required: false));
        var entity = F.Product(
            F.NewField("flag", FieldType.String, required: false),
            F.NewField("amount", FieldType.String, required: false),
            F.NewField("stamp", FieldType.String, required: false),
            F.NewField("born", FieldType.String, required: false),
            F.NewField("qty", FieldType.String, required: false));
        var olds = new[] { FieldType.Bool, FieldType.Decimal, FieldType.DateTime, FieldType.Date, FieldType.Int };
        var alter = F.Alter(entity, "Catalogue.Product: change flag, amount, stamp, born, qty to string",
            [.. entity.Fields.Skip(2).Select((f, i) =>
                (ColumnChange)F.Change(F.OldField(f.Name, olds[i], required: false, precision: 12, scale: 2), f))]);

        var r = Migrate(ws, [oldEntity],
            "INSERT INTO catalogue_product (flag, amount, stamp, born, qty) VALUES "
            + "(1, 19.9, '2026-10-28T09:05:00+01:00', '2026-10-28', 7), (0, NULL, NULL, NULL, NULL), (NULL, NULL, NULL, NULL, NULL)", alter);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        var rows = c.Query<(string? Flag, string? Amount, string? Stamp, string? Born, string? Qty)>(
            "SELECT flag, amount, stamp, born, qty FROM catalogue_product ORDER BY id").ToList();
        Assert.Equal(("true", "19.90", "2026-10-28 08:05:00.000", "2026-10-28", "7"), rows[0]);
        Assert.Equal(("false", null, null, null, null), rows[1]);
        Assert.Equal((null, null, null, null, null), rows[2]);
        foreach (var column in new[] { "flag", "amount", "stamp", "born", "qty" })
        {
            Assert.Equal("nvarchar", Type(c, column));
            Assert.True(IsNullable(c, column));
            Assert.False(HasColumn(c, "karu_new_" + column));
        }
    }

    [DbFact]
    public void Converted_to_required_string_is_not_null()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewField("flag", FieldType.Bool));
        var entity = F.Product(F.NewField("flag", FieldType.String));
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (flag) VALUES (1), (0)",
            F.Alter(entity, "Catalogue.Product: change flag (bool to string)", [F.Change(F.OldField("flag", FieldType.Bool), entity.Fields[^1])]));
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(["true", "false"], c.Query<string>("SELECT flag FROM catalogue_product ORDER BY id"));
        Assert.False(IsNullable(c, "flag"));
    }

    [DbFact]
    public void Optional_enum_with_a_default_made_required()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewField("grade", FieldType.Enum, required: false, values: ["A", "B"], defaultValue: "A"));
        var entity = F.Product(F.NewField("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A"));
        var change = F.Change(F.OldField("grade", FieldType.Enum, required: false), entity.Fields[^1]);
        Assert.Equal("A", change.Conversion.FillNullsWith);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (grade) VALUES (NULL), ('B')",
            F.Alter(entity, "Catalogue.Product: required grade", [change]));
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(["A", "B"], c.Query<string>("SELECT grade FROM catalogue_product ORDER BY id"));
        Assert.False(IsNullable(c, "grade"));
    }

    [DbFact]
    public void Required_enum_with_a_default_added()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewField("sku", FieldType.String));
        var entity = F.Product(F.NewField("sku", FieldType.String),
            F.NewField("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A"));
        var add = F.Add(entity.Fields[^1]);
        Assert.Equal(new FillValue("A"), add.Fill);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (sku) VALUES ('S1'), ('S2')",
            F.Alter(entity, "Catalogue.Product: add grade", [add]));
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(["A", "A"], c.Query<string>("SELECT grade FROM catalogue_product ORDER BY id"));
        Assert.False(IsNullable(c, "grade"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID('catalogue_product')"));
    }

    [DbFact]
    public void Optional_to_required_with_missing_values_is_rolled_back()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewField("sku", FieldType.String), F.NewField("ean", FieldType.String, required: false));
        var entity = F.Product(F.NewField("sku", FieldType.String), F.NewField("ean", FieldType.String),
            F.NewField("note", FieldType.String, required: false));
        var alter = F.Alter(entity, "Catalogue.Product: add note; required ean",
            [F.Change(F.OldField("ean", FieldType.String, required: false), entity.Fields[^2]), F.Add(entity.Fields[^1])]);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (sku, ean) VALUES ('S1', '400'), ('S2', NULL)", alter);

        Assert.False(r.Succeeded);
        Assert.Equal(MigrationFailureKind.ScriptFailed, r.Failure!.Kind);
        Assert.Equal("0002_alter_product.sql", r.Failure.Script);
        Assert.Empty(r.Applied);
        using var c = Open(ws);
        Assert.Equal(["0001_create.sql"], c.Query<string>("SELECT name FROM karu_migrations ORDER BY name"));
        Assert.True(IsNullable(c, "ean"));
        Assert.False(HasColumn(c, "note"));
        Assert.Equal(["400", null], c.Query<string?>("SELECT ean FROM catalogue_product ORDER BY id"));
    }

    private static EntityDef Brand() => new("catalogue", "Brand",
        [new FieldDef("name", FieldType.String, "name", new Label("name", "name"), required: true)]);

    [DbFact]
    public void Reference_column_renamed_keeps_values_index_and_enforced_foreign_key()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewRef("brand", "Brand"));
        var entity = F.Product(F.NewRef("maker", "Brand", renamedFrom: "brand"));
        var alter = F.Alter(entity, "Catalogue.Product: rename brand to maker",
            [F.Change(F.OldField("brand", FieldType.Ref, target: "Brand"), entity.Fields[^1])],
            renamed: [("ix_catalogue_product_brand_id", "ix_catalogue_product_maker_id")]);
        var r = Migrate(ws, [Brand(), oldEntity],
            "INSERT INTO catalogue_brand (name) VALUES ('Lumen'); INSERT INTO catalogue_product (brand_id) VALUES (1)", alter);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(1L, c.ExecuteScalar<long>("SELECT maker_id FROM catalogue_product"));
        var ex = Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO catalogue_product (maker_id) VALUES (999)"));
        Assert.Contains("FOREIGN KEY", ex.Message);
        Assert.Equal(["fk_catalogue_product_maker_id"], c.Query<string>(
            "SELECT name FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('catalogue_product')"));
        Assert.Equal(["ix_catalogue_product_maker_id"], c.Query<string>(
            "SELECT name FROM sys.indexes WHERE object_id = OBJECT_ID('catalogue_product') AND name LIKE 'ix[_]%'"));
    }

    [DbFact]
    public void Indexed_reference_made_required_recreates_its_index_and_foreign_key()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewRef("brand", "Brand", required: false));
        var entity = F.Product(F.NewRef("brand", "Brand"));
        var alter = F.Alter(entity, "Catalogue.Product: required brand",
            [F.Change(F.OldField("brand", FieldType.Ref, required: false, target: "Brand"), entity.Fields[^1])]);
        var r = Migrate(ws, [Brand(), oldEntity],
            "INSERT INTO catalogue_brand (name) VALUES ('Lumen'); INSERT INTO catalogue_product (brand_id) VALUES (1), (1)", alter);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.False(IsNullable(c, "brand_id"));
        Assert.Equal(["fk_catalogue_product_brand_id"], c.Query<string>(
            "SELECT name FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('catalogue_product')"));
        Assert.Equal(["ix_catalogue_product_brand_id"], c.Query<string>(
            "SELECT name FROM sys.indexes WHERE object_id = OBJECT_ID('catalogue_product') AND name LIKE 'ix[_]%'"));
        Assert.Equal([1L, 1L], c.Query<long>("SELECT brand_id FROM catalogue_product ORDER BY id"));
        Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO catalogue_product (brand_id) VALUES (999)"));
    }

    [DbFact]
    public void Value_too_long_for_the_new_column_fails_the_script_and_changes_nothing()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewField("amount", FieldType.Decimal, precision: 12, scale: 2));
        var entity = F.Product(F.NewField("amount", FieldType.String, max: 5));
        var alter = F.Alter(entity, "Catalogue.Product: change amount (decimal to string)",
            [F.Change(F.OldField("amount", FieldType.Decimal, precision: 12, scale: 2), entity.Fields[^1])]);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (amount) VALUES (12345.67), (1.5)", alter);

        Assert.False(r.Succeeded);
        Assert.Equal(MigrationFailureKind.ScriptFailed, r.Failure!.Kind);
        Assert.Equal("0002_alter_product.sql", r.Failure.Script);
        Assert.Empty(r.Applied);
        using var c = Open(ws);
        Assert.Equal(["0001_create.sql"], c.Query<string>("SELECT name FROM karu_migrations ORDER BY name"));
        Assert.Equal("decimal", Type(c, "amount"));
        Assert.False(HasColumn(c, "karu_new_amount"));
        Assert.Equal([12345.67m, 1.5m], c.Query<decimal>("SELECT amount FROM catalogue_product ORDER BY id"));
    }

    [DbFact]
    public void Golden_alter_product_applies_to_the_sample_catalogue_and_keeps_rows()
    {
        using var ws = new SqlServerAlterWorkspace();
        EntityDef Named(string name) => new("catalogue", name,
            [new FieldDef("name", FieldType.String, "name", new Label("name", "name"), required: true, unique: true)]);
        var oldProduct = F.Product(
            F.NewField("sku", FieldType.String, unique: true),
            F.NewField("name", FieldType.String),
            F.NewRef("brand", "Brand"),
            F.NewRef("category", "Category"),
            F.NewField("price", FieldType.Decimal, precision: 12, scale: 2),
            F.NewField("warrantyMonths", FieldType.Int),
            F.NewField("status", FieldType.Enum, values: ["Draft", "Active", "Discontinued"], defaultValue: "Draft"));
        var r = Migrate(ws, [Named("Brand"), Named("Category"), oldProduct],
            "INSERT INTO catalogue_brand (name) VALUES ('Lumen'); INSERT INTO catalogue_category (name) VALUES ('Audio');"
            + "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_months, status, deleted_at) VALUES "
            + "('S1', 'One', 1, 1, 19.9, 12, 'Active', NULL), ('S2', 'Two', 1, 1, 5, 24, 'Draft', '2026-10-01T00:00:00Z')",
            F.AlterProduct());
        Assert.True(r.Succeeded, r.Failure?.Message);
        Assert.Equal(File.ReadAllText(Path.Combine(TestSupport.GoldenDir, "alter_product.sqlserver.sql")),
            File.ReadAllText(Path.Combine(ws.Dir, "0002_alter_product.sql"))[Header.Length..]);

        using var c = Open(ws);
        var rows = c.Query<(long Id, string Price, int WarrantyPeriod, string Status, string? Ean, bool Deleted)>(
            "SELECT id, CAST(price AS varchar(40)), warranty_period, status, ean, CAST(CASE WHEN deleted_at IS NOT NULL THEN 1 ELSE 0 END AS bit) "
            + "FROM catalogue_product ORDER BY id").ToList();
        Assert.Equal([(1L, "19.90", 12, "Active", null, false), (2L, "5.00", 24, "Draft", null, true)], rows);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID('catalogue_product') "
            + "AND name = 'ux_catalogue_product_name' AND is_unique = 1 AND has_filter = 1"));
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID('catalogue_product') AND name = 'ux_catalogue_product_sku'"));
        Assert.Equal(2, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('catalogue_product')"));
    }

    [DbFact]
    public void Text_columns_keep_the_binary_collation_after_ALTER_COLUMN()
    {
        using var ws = new SqlServerAlterWorkspace();
        var oldEntity = F.Product(F.NewField("title", FieldType.String, max: 40), F.NewField("grade", FieldType.Enum, values: ["A", "B"]));
        var entity = F.Product(F.NewField("title", FieldType.String, required: false, max: 40), F.NewField("grade", FieldType.String));
        var alter = F.Alter(entity, "Catalogue.Product: optional title; grade to string",
            [F.Change(F.OldField("title", FieldType.String), entity.Fields[^2]), F.Change(F.OldField("grade", FieldType.Enum), entity.Fields[^1])]);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (title, grade) VALUES (N'a', N'A')", alter);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        foreach (var column in new[] { "title", "grade" })
            Assert.Equal("Latin1_General_100_BIN2", c.ExecuteScalar<string>(
                "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = @column", new { column }));
        Assert.True(IsNullable(c, "title"));
    }
}
