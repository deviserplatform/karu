using System.Data.Common;
using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.Migrations.MigrationTestSupport;
using F = Karu.Data.PostgreSql.Tests.AlterFixtures;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Generated PostgreSQL ALTER scripts applied with <see cref="MigrationRunner"/> on a fresh schema per test
/// (task 6.3). Each test writes <c>0001_create.sql</c> from the old entities, applies it, inserts rows, then writes
/// and applies <c>0002_alter_product.sql</c> rendered from a code-built <see cref="AlterTable"/>.</summary>
public class AlterExecutionTests
{
    private static string Script(IEnumerable<SchemaOperation> ops, PostgreSqlProvider p) =>
        "-- test script\n\n" + string.Join("\n\n", ops.Select(p.Ddl.Render)) + "\n";

    /// <summary>Applies 0001 (create <paramref name="oldEntities"/>), runs <paramref name="seed"/>, then applies 0002 with
    /// <paramref name="alter"/> through <paramref name="runner"/> (default: the workspace provider).</summary>
    private static MigrationResult Migrate(Workspace ws, EntityDef[] oldEntities, string seed, AlterTable alter,
        PostgreSqlProvider? runner = null)
    {
        ws.AddScript("0001_create.sql", Script(oldEntities.SelectMany(SchemaOperation.ForNewEntity), ws.Provider));
        var first = new MigrationRunner(ws.Provider).Migrate(ws.PostgreSqlDir);
        Assert.True(first.Succeeded, first.Failure?.Message);
        using (var c = ws.Provider.Connections.Open()) c.Execute(seed);
        ws.AddScript("0002_alter_product.sql", Script([alter], ws.Provider));
        return new MigrationRunner(runner ?? ws.Provider).Migrate(ws.PostgreSqlDir);
    }

    private static DbConnection Open(Workspace ws) => ws.Provider.Connections.Open();

    private static string? IsNullable(DbConnection c, string column) => c.ExecuteScalar<string?>(
        "SELECT is_nullable FROM information_schema.columns WHERE table_schema = current_schema() "
        + "AND table_name = 'catalogue_product' AND column_name = @column", new { column });

    [PostgresFact]
    public void Int_to_decimal()
    {
        using var ws = new Workspace();
        var oldEntity = F.Product(F.NewField("warrantyMonths", FieldType.Int));
        var entity = F.Product(F.NewField("warrantyMonths", FieldType.Decimal));
        var alter = F.Alter(entity, "Catalogue.Product: change warrantyMonths (int to decimal)",
            [F.Change(F.OldField("warrantyMonths", FieldType.Int), entity.Fields[^1])]);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (warranty_months) VALUES (12), (24)", alter);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(["12.00", "24.00"], c.Query<string>("SELECT warranty_months::text FROM catalogue_product ORDER BY id"));
        Assert.Equal([12.00m, 24.00m], c.Query<decimal>("SELECT warranty_months FROM catalogue_product ORDER BY id"));
        Assert.Equal("numeric", c.ExecuteScalar<string>("SELECT data_type FROM information_schema.columns WHERE "
            + "table_schema = current_schema() AND table_name = 'catalogue_product' AND column_name = 'warranty_months'"));
        Assert.Equal("NO", IsNullable(c, "warranty_months"));
    }

    [PostgresFact]
    public void Converted_to_string_with_session_time_zone_Europe_Berlin()
    {
        using var ws = new Workspace();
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

        // A provider whose sessions run in Europe/Berlin (UTC+1 on 2026-10-28): the stored text must still be UTC.
        using var berlin = new PostgreSqlProvider(ws.Schema.ConnectionString + ";Timezone=Europe/Berlin");
        using (var check = berlin.Connections.Open())
            Assert.Equal("Europe/Berlin", check.ExecuteScalar<string>("SHOW TIME ZONE"));
        var r = Migrate(ws, [oldEntity],
            "INSERT INTO catalogue_product (flag, amount, stamp, born, qty) VALUES "
            + "(true, 19.9, '2026-10-28T08:05:00Z', '2026-10-28', 7), (false, NULL, NULL, NULL, NULL), (NULL, NULL, NULL, NULL, NULL)",
            alter, berlin);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = berlin.Connections.Open();
        var rows = c.Query<(string? Flag, string? Amount, string? Stamp, string? Born, string? Qty)>(
            "SELECT flag, amount, stamp, born, qty FROM catalogue_product ORDER BY id").ToList();
        Assert.Equal(("true", "19.90", "2026-10-28 08:05:00.000", "2026-10-28", "7"), rows[0]);
        Assert.Equal(("false", null, null, null, null), rows[1]);
        Assert.Equal((null, null, null, null, null), rows[2]);
        Assert.Equal("C", c.ExecuteScalar<string>("SELECT collation_name FROM information_schema.columns WHERE "
            + "table_schema = current_schema() AND table_name = 'catalogue_product' AND column_name = 'stamp'"));
    }

    [PostgresFact]
    public void Optional_enum_with_a_default_made_required()
    {
        using var ws = new Workspace();
        var oldEntity = F.Product(F.NewField("grade", FieldType.Enum, required: false, values: ["A", "B"], defaultValue: "A"));
        var entity = F.Product(F.NewField("grade", FieldType.Enum, values: ["A", "B"], defaultValue: "A"));
        var change = F.Change(F.OldField("grade", FieldType.Enum, required: false), entity.Fields[^1]);
        Assert.Equal("A", change.Conversion.FillNullsWith);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (grade) VALUES (NULL), ('B')",
            F.Alter(entity, "Catalogue.Product: required grade", [change]));
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(["A", "B"], c.Query<string>("SELECT grade FROM catalogue_product ORDER BY id"));
        Assert.Equal("NO", IsNullable(c, "grade"));
    }

    [PostgresFact]
    public void Required_enum_with_a_default_added()
    {
        using var ws = new Workspace();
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
        Assert.Equal("NO", IsNullable(c, "grade"));
        Assert.Null(c.ExecuteScalar<string?>("SELECT column_default FROM information_schema.columns WHERE "
            + "table_schema = current_schema() AND table_name = 'catalogue_product' AND column_name = 'grade'"));
    }

    [PostgresFact]
    public void Optional_to_required_with_missing_values_is_rolled_back()
    {
        using var ws = new Workspace();
        var oldEntity = F.Product(F.NewField("sku", FieldType.String), F.NewField("ean", FieldType.String, required: false));
        var entity = F.Product(F.NewField("sku", FieldType.String), F.NewField("ean", FieldType.String),
            F.NewField("note", FieldType.String, required: false));
        var alter = F.Alter(entity, "Catalogue.Product: add note; required ean",
            [F.Change(F.OldField("ean", FieldType.String, required: false), entity.Fields[3]), F.Add(entity.Fields[4])]);
        var r = Migrate(ws, [oldEntity], "INSERT INTO catalogue_product (sku, ean) VALUES ('S1', '400'), ('S2', NULL)", alter);

        Assert.False(r.Succeeded);
        Assert.Equal(MigrationFailureKind.ScriptFailed, r.Failure!.Kind);
        Assert.Equal("0002_alter_product.sql", r.Failure.Script);
        Assert.Empty(r.Applied);
        using var c = Open(ws);
        Assert.Equal(["0001_create.sql"], c.Query<string>("SELECT name FROM karu_migrations ORDER BY name"));
        Assert.Equal("YES", IsNullable(c, "ean"));
        Assert.Null(IsNullable(c, "note"));
        Assert.Equal(["400", null], c.Query<string?>("SELECT ean FROM catalogue_product ORDER BY id"));
    }

    [PostgresFact]
    public void Reference_column_renamed_keeps_values_index_and_enforced_foreign_key()
    {
        using var ws = new Workspace();
        var brand = new EntityDef("catalogue", "Brand",
            [new FieldDef("name", FieldType.String, "name", new Label("name", "name"), required: true)]);
        var oldEntity = F.Product(F.NewRef("brand", "Brand"));
        var entity = F.Product(F.NewRef("maker", "Brand", renamedFrom: "brand"));
        var alter = F.Alter(entity, "Catalogue.Product: rename brand to maker",
            [F.Change(F.OldField("brand", FieldType.Ref, target: "Brand"), entity.Fields[^1])],
            renamed: [("ix_catalogue_product_brand_id", "ix_catalogue_product_maker_id")]);
        var r = Migrate(ws, [brand, oldEntity],
            "INSERT INTO catalogue_brand (name) VALUES ('Lumen'); INSERT INTO catalogue_product (brand_id) VALUES (1)", alter);
        Assert.True(r.Succeeded, r.Failure?.Message);

        using var c = Open(ws);
        Assert.Equal(1L, c.ExecuteScalar<long>("SELECT maker_id FROM catalogue_product"));
        var ex = Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO catalogue_product (maker_id) VALUES (999)"));
        Assert.Equal("23503", ex.SqlState);
        Assert.Equal(["catalogue_product_maker_id_fkey"], c.Query<string>(
            "SELECT conname FROM pg_constraint WHERE conrelid = 'catalogue_product'::regclass AND contype = 'f'"));
        Assert.Equal(["ix_catalogue_product_maker_id"], c.Query<string>(
            "SELECT indexname FROM pg_indexes WHERE schemaname = current_schema() AND tablename = 'catalogue_product' "
            + "AND indexname LIKE 'ix_%'"));
    }

    [PostgresFact]
    public void Golden_alter_product_applies_to_the_sample_catalogue_and_keeps_rows()
    {
        using var ws = new Workspace();
        EntityDef Named(string name) => new("catalogue", name,
            [new FieldDef("name", FieldType.String, "name", new Label("name", "name"), required: true, unique: true)]);
        var r = Migrate(ws, [Named("Brand"), Named("Category"), F.SampleProductModel()],
            "INSERT INTO catalogue_brand (name) VALUES ('Lumen'); INSERT INTO catalogue_category (name) VALUES ('Audio');"
            + "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_months, status, deleted_at) VALUES "
            + "('S1', 'One', 1, 1, 19.9, 12, 'Active', NULL), ('S2', 'Two', 1, 1, 5, 24, 'Draft', '2026-10-01T00:00:00Z')",
            F.AlterProduct());
        Assert.True(r.Succeeded, r.Failure?.Message);
        Assert.Equal(File.ReadAllText(Path.Combine(TestSupport.GoldenDir, "alter_product.postgresql.sql")),
            File.ReadAllText(Path.Combine(ws.PostgreSqlDir, "0002_alter_product.sql"))["-- test script\n\n".Length..]);

        using var c = Open(ws);
        var rows = c.Query<(long Id, string Price, int WarrantyPeriod, string Status, string? Ean, bool Deleted)>(
            "SELECT id, price::text, warranty_period, status, ean, deleted_at IS NOT NULL FROM catalogue_product ORDER BY id").ToList();
        Assert.Equal([(1L, "19.90", 12, "Active", null, false), (2L, "5.00", 24, "Draft", null, true)], rows);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM pg_indexes WHERE schemaname = current_schema() "
            + "AND indexname = 'ux_catalogue_product_name'"));
    }
}
