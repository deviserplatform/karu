using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.AlterProductFixture;
using static Karu.Data.Sqlite.Tests.Migrations.MigrationTestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>Runs rendered rebuild DDL through <see cref="MigrationRunner"/> on a temp database with rows
/// (add-alter-migrations D7, D11; schema-migrations "Automatic conversions", "Existing rows survive").</summary>
public class AlterExecutionTests
{
    private const string Create = "0001_create.sql";
    private const string AlterScript = "0002_alter.sql";

    /// <summary>A workspace migrated with the create DDL of <paramref name="entities"/> followed by <paramref name="rows"/>.</summary>
    private static Workspace Migrated(EntityDef[] entities, params string[] rows)
    {
        var ws = new Workspace();
        var ddl = entities.SelectMany(SchemaOperation.ForNewEntity).Select(ws.Provider.Ddl.Render);
        ws.AddScript(Create, string.Join("\n\n", [.. ddl, .. rows]) + "\n");
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        return ws;
    }

    private static MigrationResult Apply(Workspace ws, string script, AlterTable alter)
    {
        ws.AddScript(script, ws.Provider.Ddl.Render(alter) + "\n");
        return new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
    }

    private static AlterTable Alter(EntityDef entity, params ColumnChange[] columns) =>
        new(entity, $"{entity.QualifiedName}: test", columns, [], [], []);

    private static AlterColumn Change(FieldDef old, FieldDef @new) => new(old, @new, Conversions.Classify(old, @new));

    private static EntityDef Product(params FieldDef[] fields) => new("catalogue", "Product", fields);

    private static List<object?> Column(Workspace ws, string column, string table = "catalogue_product")
    {
        using var c = ws.Provider.Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT \"{column}\" FROM \"{table}\" ORDER BY id";
        using var reader = cmd.ExecuteReader();
        var values = new List<object?>();
        while (reader.Read()) values.Add(reader.IsDBNull(0) ? null : reader.GetValue(0));
        return values;
    }

    private static long Scalar(Workspace ws, string sql)
    {
        using var c = ws.Provider.Connections.Open();
        return c.ExecuteScalar<long>(sql);
    }

    [Fact]
    public void Int_to_decimal()
    {
        var old = Old("warrantyMonths", FieldType.Int);
        using var ws = Migrated([Product(old)],
            "INSERT INTO catalogue_product (warranty_months) VALUES (12);", "INSERT INTO catalogue_product (warranty_months) VALUES (24);");
        var @new = New("warrantyMonths", FieldType.Decimal);
        Assert.True(Apply(ws, AlterScript, Alter(Product(@new), Change(old, @new))).Succeeded);
        Assert.Equal([12.0, 24.0], Column(ws, "warranty_months").Cast<double>());
        Assert.Equal(2, Scalar(ws, "SELECT COUNT(*) FROM catalogue_product WHERE typeof(warranty_months) = 'real'"));
    }

    [Fact]
    public void Converted_to_string()
    {
        FieldDef[] olds =
        [
            Old("flag", FieldType.Bool, required: false), Old("amount", FieldType.Decimal, required: false, precision: 12, scale: 2),
            Old("at", FieldType.DateTime, required: false), Old("count", FieldType.Int, required: false),
            Old("day", FieldType.Date, required: false),
        ];
        using var ws = Migrated([Product(olds)],
            "INSERT INTO catalogue_product (flag, amount, at, count, day) VALUES (1, 19.9, '2026-10-28 08:05:00.000', 42, '2026-10-28');",
            "INSERT INTO catalogue_product (flag) VALUES (0);",
            "INSERT INTO catalogue_product (flag) VALUES (NULL);");
        var news = olds.Select(o => New(o.Name, FieldType.String, required: false)).ToArray();
        Assert.True(Apply(ws, AlterScript, Alter(Product(news), [.. olds.Zip(news, Change)])).Succeeded);
        Assert.Equal(["true", "false", null], Column(ws, "flag"));
        Assert.Equal(["19.90", null, null], Column(ws, "amount"));
        Assert.Equal(["2026-10-28 08:05:00.000", null, null], Column(ws, "at"));
        Assert.Equal(["42", null, null], Column(ws, "count"));
        Assert.Equal(["2026-10-28", null, null], Column(ws, "day"));
    }

    [Fact]
    public void Null_kept_in_a_conversion()
    {
        var old = Old("price", FieldType.Decimal, required: false, precision: 12, scale: 2);
        using var ws = Migrated([Product(old)],
            "INSERT INTO catalogue_product (price) VALUES (NULL);", "INSERT INTO catalogue_product (price) VALUES (5);");
        var @new = New("price", FieldType.String, required: false);
        Assert.True(Apply(ws, AlterScript, Alter(Product(@new), Change(old, @new))).Succeeded);
        Assert.Equal([null, "5.00"], Column(ws, "price"));
    }

    [Fact]
    public void Optional_enum_with_a_default_made_required()
    {
        var old = Old("grade", FieldType.Enum, required: false);
        using var ws = Migrated([Product(old)],
            "INSERT INTO catalogue_product (grade) VALUES (NULL);", "INSERT INTO catalogue_product (grade) VALUES ('B');");
        var @new = New("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A");
        Assert.True(Apply(ws, AlterScript, Alter(Product(@new), Change(old, @new))).Succeeded);
        Assert.Equal(["A", "B"], Column(ws, "grade"));
        Assert.Equal(1, Scalar(ws, "SELECT \"notnull\" FROM pragma_table_info('catalogue_product') WHERE name = 'grade'"));
    }

    [Fact]
    public void Required_enum_with_a_default_added()
    {
        var sku = Old("sku", FieldType.String);
        using var ws = Migrated([Product(sku)],
            "INSERT INTO catalogue_product (sku) VALUES ('A1');", "INSERT INTO catalogue_product (sku) VALUES ('B2');");
        var grade = New("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A");
        Assert.True(Apply(ws, AlterScript, Alter(Product(New("sku", FieldType.String), grade), new AddColumn(grade, Conversions.Fill(grade)))).Succeeded);
        Assert.Equal(["A", "A"], Column(ws, "grade"));
        Assert.Equal(["A1", "B2"], Column(ws, "sku"));
    }

    [Fact]
    public void Optional_to_required_with_missing_values_is_rolled_back()
    {
        var old = Old("ean", FieldType.String, required: false);
        using var ws = Migrated([Product(old)],
            "INSERT INTO catalogue_product (ean) VALUES (NULL);", "INSERT INTO catalogue_product (ean) VALUES ('4006381333931');");
        var @new = New("ean", FieldType.String);
        var r = Apply(ws, AlterScript, Alter(Product(@new), Change(old, @new)));
        Assert.False(r.Succeeded);
        Assert.Equal(AlterScript, r.Failure!.Script);
        Assert.Equal(MigrationFailureKind.ScriptFailed, r.Failure.Kind);
        Assert.Equal([null, "4006381333931"], Column(ws, "ean"));
        Assert.Equal(0, Scalar(ws, "SELECT \"notnull\" FROM pragma_table_info('catalogue_product') WHERE name = 'ean'"));
        Assert.Equal(0, Scalar(ws, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'karu_new_catalogue_product'"));
        Assert.Equal(1, Scalar(ws, "SELECT COUNT(*) FROM karu_migrations"));
    }

    [Fact]
    public void Rebuild_keeps_soft_deleted_rows_ids_and_references_from_another_table()
    {
        var brandName = Old("name", FieldType.String, unique: true);
        var brand = new EntityDef("catalogue", "Brand", [brandName]);
        FieldDef[] olds = [Old("sku", FieldType.String, unique: true), Old("brand", FieldType.Ref, target: "Brand")];
        using var ws = Migrated([brand, Product(olds)],
            "INSERT INTO catalogue_brand (id, name) VALUES (1, 'Lumen'), (2, 'Nordwave');",
            "INSERT INTO catalogue_product (id, deleted_at, sku, brand_id) VALUES " +
                "(3, NULL, 'A', 1), (5, '2026-10-29 10:00:00.000', 'B', 2), (8, NULL, 'C', 2);");

        // Product rebuilt (ean added).
        var ean = New("ean", FieldType.String, required: false);
        var product = Product(New("sku", FieldType.String, unique: true), New("brand", FieldType.Ref, target: "Brand"), ean);
        Assert.True(Apply(ws, AlterScript, Alter(product, new AddColumn(ean, Conversions.Fill(ean)))).Succeeded);
        Assert.Equal([3L, 5L, 8L], Column(ws, "id").Cast<long>());
        Assert.Equal([null, "2026-10-29 10:00:00.000", null], Column(ws, "deleted_at"));
        Assert.Equal([1L, 2L, 2L], Column(ws, "brand_id").Cast<long>());
        Assert.Equal([null, null, null], Column(ws, "ean"));
        Assert.Equal(1, Scalar(ws, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ux_catalogue_product_sku'"));
        Assert.Equal(1, Scalar(ws, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_catalogue_product_brand_id'"));
        using (var c = ws.Provider.Connections.Open())
        {
            c.Execute("INSERT INTO catalogue_product (sku, brand_id) VALUES ('D', 1)");
            Assert.Equal(9L, c.ExecuteScalar<long>("SELECT MAX(id) FROM catalogue_product"));
        }

        // Referenced table rebuilt (country added): products still reference their brands, and enforcement is back on.
        var country = New("country", FieldType.String, required: false);
        var newBrand = new EntityDef("catalogue", "Brand", [New("name", FieldType.String, unique: true), country]);
        Assert.True(Apply(ws, "0003_alter_brand.sql", Alter(newBrand, new AddColumn(country, Conversions.Fill(country)))).Succeeded);
        Assert.Equal(["Lumen", "Nordwave"], Column(ws, "name", "catalogue_brand"));
        Assert.Equal([1L, 2L, 2L, 1L], Column(ws, "brand_id").Cast<long>());
        Assert.Equal(0, Scalar(ws, "SELECT COUNT(*) FROM pragma_foreign_key_check"));
        using (var c = ws.Provider.Connections.Open())
        {
            Assert.Equal("catalogue_brand", c.ExecuteScalar<string>("SELECT \"table\" FROM pragma_foreign_key_list('catalogue_product')"));
            Assert.ThrowsAny<System.Data.Common.DbException>(() => c.Execute("INSERT INTO catalogue_product (sku, brand_id) VALUES ('E', 999)"));
        }
    }

    [Fact]
    public void Renamed_column_keeps_its_values()
    {
        var old = Old("warrantyMonths", FieldType.Int);
        using var ws = Migrated([Product(old)], "INSERT INTO catalogue_product (warranty_months) VALUES (12), (24);");
        var @new = New("warrantyPeriod", FieldType.Int, renamedFrom: "warrantyMonths");
        Assert.True(Apply(ws, AlterScript, Alter(Product(@new), Change(old, @new))).Succeeded);
        Assert.Equal([12L, 24L], Column(ws, "warranty_period").Cast<long>());
        Assert.Equal(0, Scalar(ws, "SELECT COUNT(*) FROM pragma_table_info('catalogue_product') WHERE name = 'warranty_months'"));
    }

    [Fact]
    public void Review_conversion_selects_the_old_column_through_the_placeholder_and_is_refused_until_replaced()
    {
        var old = Old("category", FieldType.Enum);
        var category = new EntityDef("catalogue", "Category", [Old("name", FieldType.String, unique: true)]);
        using var ws = Migrated([category, Product(old)], "INSERT INTO catalogue_category (id, name) VALUES (1, 'Audio');",
            "INSERT INTO catalogue_product (category) VALUES ('Audio');");
        var @new = New("category", FieldType.Ref, target: "Category");
        var alter = Alter(Product(@new), Change(old, @new));
        var sql = ws.Provider.Ddl.Render(alter);
        var select = sql[sql.IndexOf("SELECT ", StringComparison.Ordinal)..sql.IndexOf(" FROM \"catalogue_product\";", StringComparison.Ordinal)];
        Assert.Equal("SELECT \"id\", \"deleted_at\", karu_review('Catalogue.Product.category: enum to ref', \"category\")", select);

        var r = Apply(ws, AlterScript, alter);
        Assert.Equal(MigrationFailureKind.Unreviewed, r.Failure!.Kind);

        // The reviewer's lookup replaces the call; the rebuilt column then references the category.
        var reviewed = sql.Replace("karu_review('Catalogue.Product.category: enum to ref', \"category\")",
            "(SELECT c.\"id\" FROM \"catalogue_category\" c WHERE c.\"name\" = \"category\")");
        ws.AddScript(AlterScript, reviewed + "\n");
        Assert.True(new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir).Succeeded);
        Assert.Equal([1L], Column(ws, "category_id").Cast<long>());
    }
}
