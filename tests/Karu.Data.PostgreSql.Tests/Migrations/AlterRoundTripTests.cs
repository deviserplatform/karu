using System.Data.Common;
using Dapper;
using Karu.Data.Migrations;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.Migrations.MigrationTestSupport;

namespace Karu.Data.PostgreSql.Tests.Migrations;

/// <summary>
/// add-alter-migrations task 8.1 on PostgreSQL, the twin of Karu.Data.Sqlite.Tests/Migrations/AlterRoundTripTests: the
/// catalogue snapshot migrated with its create script in a fresh schema, rows inserted, the alter script planned with
/// <see cref="ScriptWriter.Plan"/> and applied with <see cref="MigrationRunner"/>. Rows are compared by column name
/// (design D11: PostgreSQL appends added columns at the end).
/// </summary>
public class AlterRoundTripTests
{
    private static FieldDef F(string entity, string name, FieldType type, bool required = true, bool unique = false,
        IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name),
            required: required, unique: unique, enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target, bool required = true) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name), required: required,
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    /// <summary>The entities of samples/backoffice in declaration order (as Karu.Data.Sqlite.Tests'
    /// <c>MigrationTestSupport.SampleCatalogueSnapshot</c>, copied, not referenced).</summary>
    private static ModelSnapshot SampleCatalogueSnapshot() => ModelSnapshot.From(
    [
        new EntityDef("catalogue", "Product",
        [
            F("Product", "sku", FieldType.String, unique: true),
            F("Product", "name", FieldType.String),
            Ref("Product", "brand", "Brand"),
            Ref("Product", "category", "Category"),
            F("Product", "price", FieldType.Decimal),
            F("Product", "warrantyMonths", FieldType.Int),
            F("Product", "status", FieldType.Enum, values: ["Draft", "Active", "Discontinued"]),
        ]),
        new EntityDef("catalogue", "Brand", [F("Brand", "name", FieldType.String, unique: true)]),
        new EntityDef("catalogue", "Category",
            [F("Category", "name", FieldType.String, unique: true), Ref("Category", "parent", "Category", required: false)]),
    ]);

    private static FieldDef With(FieldDef f, string? name = null, bool? unique = null, string? renamedFrom = null) =>
        new(name ?? f.Name, f.Type, name is null ? f.Column : f.Type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            f.Label, f.Required, unique ?? f.Unique, f.Min, f.Max, f.EnumValues, f.EnumLabels, f.Precision, f.Scale, f.ReadOnly,
            f.Target, f.Default, renamedFrom ?? f.RenamedFrom);

    private static FieldDef Optional(string entity, string name, FieldType type) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name));

    private static ModelSnapshot Changed(ModelSnapshot old, string entity, Func<IReadOnlyList<FieldDef>, IEnumerable<FieldDef>> change) =>
        ModelSnapshot.From(old.Tables.Select(t => t.Entity == entity
            ? new EntityDef(t.Source!.Feature, t.Source.Name, change(t.Source.DeclaredFields))
            : t.Source!));

    private static ModelSnapshot ProductChanged(ModelSnapshot old) => Changed(old, "Catalogue.Product", fields =>
    [
        .. fields.Select(f => f.Name switch
        {
            "name" => With(f, unique: true),
            "warrantyMonths" => With(f, name: "warrantyPeriod", renamedFrom: "warrantyMonths"),
            _ => f,
        }),
        Optional("Product", "ean", FieldType.String),
    ]);

    private static ModelSnapshot BrandChanged(ModelSnapshot old) =>
        Changed(old, "Catalogue.Brand", fields => [.. fields, Optional("Brand", "country", FieldType.String)]);

    /// <summary>The rows of the SQLite twin: two brands, one category, three products (the second soft-deleted).</summary>
    private const string Seed =
        "INSERT INTO catalogue_brand (name) VALUES ('Lumina'), ('Nordwave');\n" +
        "INSERT INTO catalogue_category (name) VALUES ('Audio');\n" +
        "INSERT INTO catalogue_product (deleted_at, sku, name, brand_id, category_id, price, warranty_months, status) VALUES " +
        "(NULL, 'TV-1', 'Vision', 1, 1, 1299.5, 24, 'Draft'), " +
        "('2026-10-29 10:00:00+00', 'TV-2', 'Vision', 2, 1, 899, 12, 'Discontinued'), " +
        "(NULL, 'SP-1', 'Sound', 2, 1, 49.99, 6, 'Active');";

    private static void Migrated(Workspace ws, ModelSnapshot old)
    {
        var create = ScriptWriter.Plan(ws.Provider, ws.PostgreSqlDir, ModelSnapshot.Empty, old, "create_catalogue");
        ScriptWriter.Write(ws.PostgreSqlDir, create.Script!);
        ScriptWriter.WriteSnapshot(ws.SnapshotPath, old);
        var r = new MigrationRunner(ws.Provider).Migrate(ws.PostgreSqlDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        using var c = ws.Provider.Connections.Open();
        c.Execute(Seed);
    }

    private static ScriptPlan Alter(Workspace ws, ModelSnapshot old, ModelSnapshot @new)
    {
        var plan = ScriptWriter.Plan(ws.Provider, ws.PostgreSqlDir, old, @new);
        Assert.Empty(plan.Unsupported);
        Assert.Empty(plan.Review);
        ScriptWriter.Write(ws.PostgreSqlDir, plan.Script!);
        var r = new MigrationRunner(ws.Provider).Migrate(ws.PostgreSqlDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        Assert.Equal([plan.Script!.FileName], r.Applied);
        return plan;
    }

    private static List<Dictionary<string, object?>> Rows(Workspace ws, string table)
    {
        using var c = ws.Provider.Connections.Open();
        return [.. c.Query($"SELECT * FROM \"{table}\" ORDER BY id")
            .Cast<IDictionary<string, object?>>()
            .Select(r => new Dictionary<string, object?>(r))];
    }

    private static List<Dictionary<string, object?>> Expected(List<Dictionary<string, object?>> rows,
        (string From, string To)? rename = null, params string[] added) =>
        [.. rows.Select(r =>
        {
            var e = new Dictionary<string, object?>(r);
            if (rename is { } rn) { e[rn.To] = e[rn.From]; e.Remove(rn.From); }
            foreach (var a in added) e[a] = null;
            return e;
        })];

    private static void AssertRows(List<Dictionary<string, object?>> expected, List<Dictionary<string, object?>> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Keys.Order(StringComparer.Ordinal), actual[i].Keys.Order(StringComparer.Ordinal));
            foreach (var (column, value) in expected[i]) Assert.True(Equals(value, actual[i][column]),
                $"row {i} column {column}: expected {value ?? "NULL"}, got {actual[i][column] ?? "NULL"}");
        }
    }

    [PostgresFact]
    public void Rows_kept_after_add_rename_and_unique()
    {
        using var ws = new Workspace();
        var old = SampleCatalogueSnapshot();
        Migrated(ws, old);
        var products = Rows(ws, "catalogue_product");
        var brands = Rows(ws, "catalogue_brand");
        Assert.Equal(3, products.Count);

        var plan = Alter(ws, old, ProductChanged(old));
        Assert.Equal("0002_alter_product.sql", plan.Script!.FileName);

        AssertRows(Expected(products, ("warranty_months", "warranty_period"), "ean"), Rows(ws, "catalogue_product"));
        AssertRows(brands, Rows(ws, "catalogue_brand"));
        Assert.Equal([24, 12, 6], Rows(ws, "catalogue_product").Select(r => (int)r["warranty_period"]!));

        using var c = ws.Provider.Connections.Open();
        Assert.Equal(1, c.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'ux_catalogue_product_name'"));
        Assert.Equal(1, c.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM pg_constraint WHERE conname = 'catalogue_product_brand_id_fkey' AND connamespace = current_schema()::regnamespace"));
        Assert.ThrowsAny<DbException>(() => c.Execute(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_period, status) VALUES ('X', 'Sound', 1, 1, 1, 1, 'Draft')"));
        Assert.ThrowsAny<DbException>(() => c.Execute(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_period, status) VALUES ('X', 'New', 999, 1, 1, 1, 'Draft')"));
        var id = c.ExecuteScalar<long>(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_period, status) VALUES ('X', 'New', 1, 1, 1, 1, 'Draft') RETURNING id");
        Assert.True(id > (long)products[^1]["id"]!, $"new id {id}");
    }

    [PostgresFact]
    public void Referenced_table_altered()
    {
        using var ws = new Workspace();
        var old = SampleCatalogueSnapshot();
        Migrated(ws, old);
        var products = Rows(ws, "catalogue_product");
        var brands = Rows(ws, "catalogue_brand");

        var plan = Alter(ws, old, BrandChanged(old));
        Assert.Equal("0002_alter_brand.sql", plan.Script!.FileName);

        AssertRows(Expected(brands, added: "country"), Rows(ws, "catalogue_brand"));
        AssertRows(products, Rows(ws, "catalogue_product"));
        using var c = ws.Provider.Connections.Open();
        Assert.Equal(2, c.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM catalogue_brand b WHERE EXISTS (SELECT 1 FROM catalogue_product p WHERE p.brand_id = b.id)"));
        Assert.ThrowsAny<DbException>(() => c.Execute(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_months, status) VALUES ('X', 'New', 999, 1, 1, 1, 'Draft')"));
        Assert.True(c.ExecuteScalar<long>("INSERT INTO catalogue_brand (name) VALUES ('Third') RETURNING id") > 2);
    }
}
