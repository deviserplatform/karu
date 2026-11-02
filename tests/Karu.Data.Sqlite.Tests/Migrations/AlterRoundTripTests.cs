using Dapper;
using Karu.Data.Migrations;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.Migrations.MigrationTestSupport;

namespace Karu.Data.Sqlite.Tests.Migrations;

/// <summary>
/// add-alter-migrations task 8.1 and 8.2 on SQLite: the catalogue snapshot migrated with its create script, rows
/// inserted, the alter script planned with <see cref="ScriptWriter.Plan"/> and applied with <see cref="MigrationRunner"/>.
/// Rows are compared by column name (design D11: the rebuild and PostgreSQL's ALTER order columns differently). The
/// PostgreSQL twin is Karu.Data.PostgreSql.Tests/Migrations/AlterRoundTripTests.
/// </summary>
public class AlterRoundTripTests
{
    private static EntityDef Source(ModelSnapshot s, string entity) => s.Tables.Single(t => t.Entity == entity).Source!;

    /// <summary><paramref name="f"/> with the given changes; a new name also gets its column from <see cref="Naming"/>.</summary>
    private static FieldDef With(FieldDef f, string? name = null, bool? unique = null, string? renamedFrom = null) =>
        new(name ?? f.Name, f.Type, name is null ? f.Column : f.Type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            f.Label, f.Required, unique ?? f.Unique, f.Min, f.Max, f.EnumValues, f.EnumLabels, f.Precision, f.Scale, f.ReadOnly,
            f.Target, f.Default, renamedFrom ?? f.RenamedFrom);

    private static FieldDef Optional(string entity, string name, FieldType type) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name));

    /// <summary>The snapshot with <paramref name="entity"/>'s declared fields replaced by <paramref name="change"/>.</summary>
    private static ModelSnapshot Changed(ModelSnapshot old, string entity, Func<IReadOnlyList<FieldDef>, IEnumerable<FieldDef>> change) =>
        ModelSnapshot.From(old.Tables.Select(t => t.Entity == entity
            ? new EntityDef(t.Source!.Feature, t.Source.Name, change(t.Source.DeclaredFields))
            : t.Source!));

    /// <summary>Spec "Rows kept on SQLite and PostgreSQL": ean added, warrantyMonths renamed to warrantyPeriod, name unique.</summary>
    internal static ModelSnapshot ProductChanged(ModelSnapshot old) => Changed(old, "Catalogue.Product", fields =>
    [
        .. fields.Select(f => f.Name switch
        {
            "name" => With(f, unique: true),
            "warrantyMonths" => With(f, name: "warrantyPeriod", renamedFrom: "warrantyMonths"),
            _ => f,
        }),
        Optional("Product", "ean", FieldType.String),
    ]);

    /// <summary>Spec "Referenced table altered": an optional field country added to Brand.</summary>
    internal static ModelSnapshot BrandChanged(ModelSnapshot old) =>
        Changed(old, "Catalogue.Brand", fields => [.. fields, Optional("Brand", "country", FieldType.String)]);

    /// <summary>Two brands, one category and three products (the second soft-deleted, sharing a live product's name),
    /// with generated ids. The PostgreSQL twin inserts the same rows.</summary>
    private const string Seed =
        "INSERT INTO catalogue_brand (name) VALUES ('Lumina'), ('Nordwave');\n" +
        "INSERT INTO catalogue_category (name) VALUES ('Audio');\n" +
        "INSERT INTO catalogue_product (deleted_at, sku, name, brand_id, category_id, price, warranty_months, status) VALUES " +
        "(NULL, 'TV-1', 'Vision', 1, 1, 1299.5, 24, 'Draft'), " +
        "('2026-10-29 10:00:00.000', 'TV-2', 'Vision', 2, 1, 899, 12, 'Discontinued'), " +
        "(NULL, 'SP-1', 'Sound', 2, 1, 49.99, 6, 'Active');";

    /// <summary>A workspace migrated with the create script of <paramref name="old"/> (and its snapshot), seeded.</summary>
    private static Workspace Migrated(ModelSnapshot old, string seed)
    {
        var ws = new Workspace();
        var create = ScriptWriter.Plan(ws.Provider, ws.SqliteDir, ModelSnapshot.Empty, old, "create_catalogue");
        ScriptWriter.Write(ws.SqliteDir, create.Script!);
        ScriptWriter.WriteSnapshot(ws.SnapshotPath, old);
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        using var c = ws.Provider.Connections.Open();
        c.Execute(seed);
        return ws;
    }

    /// <summary>Plans the next script from <paramref name="old"/> to <paramref name="new"/>, writes it and migrates.</summary>
    private static ScriptPlan Alter(Workspace ws, ModelSnapshot old, ModelSnapshot @new)
    {
        var plan = ScriptWriter.Plan(ws.Provider, ws.SqliteDir, old, @new);
        Assert.Empty(plan.Unsupported);
        Assert.Empty(plan.Review);
        ScriptWriter.Write(ws.SqliteDir, plan.Script!);
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        Assert.Equal([plan.Script!.FileName], r.Applied);
        return plan;
    }

    /// <summary>Every row of <paramref name="table"/> by id, each as column name → value.</summary>
    private static List<Dictionary<string, object?>> Rows(Workspace ws, string table)
    {
        using var c = ws.Provider.Connections.Open();
        return [.. c.Query($"SELECT * FROM \"{table}\" ORDER BY id")
            .Cast<IDictionary<string, object?>>()
            .Select(r => new Dictionary<string, object?>(r))];
    }

    /// <summary><paramref name="rows"/> with column <paramref name="from"/> renamed and <paramref name="added"/> NULL columns.</summary>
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

    [Fact]
    public void Rows_kept_after_add_rename_and_unique()
    {
        var old = SampleCatalogueSnapshot();
        using var ws = Migrated(old, Seed);
        var products = Rows(ws, "catalogue_product");
        var brands = Rows(ws, "catalogue_brand");
        Assert.Equal(3, products.Count);

        var plan = Alter(ws, old, ProductChanged(old));
        Assert.Equal("0002_alter_product.sql", plan.Script!.FileName);

        AssertRows(Expected(products, ("warranty_months", "warranty_period"), "ean"), Rows(ws, "catalogue_product"));
        AssertRows(brands, Rows(ws, "catalogue_brand"));
        Assert.Equal([24L, 12L, 6L], Rows(ws, "catalogue_product").Select(r => (long)r["warranty_period"]!));

        using var c = ws.Provider.Connections.Open();
        Assert.Equal(0, c.ExecuteScalar<long>("SELECT COUNT(*) FROM pragma_foreign_key_check"));
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ux_catalogue_product_name'"));
        // The new unique index covers live rows only, and references are still enforced.
        Assert.ThrowsAny<System.Data.Common.DbException>(() => c.Execute(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_period, status) VALUES ('X', 'Sound', 1, 1, 1, 1, 'Draft')"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => c.Execute(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_period, status) VALUES ('X', 'New', 999, 1, 1, 1, 'Draft')"));
        var id = c.ExecuteScalar<long>(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_period, status) VALUES ('X', 'New', 1, 1, 1, 1, 'Draft') RETURNING id");
        Assert.True(id > (long)products[^1]["id"]!, $"new id {id}");
    }

    [Fact]
    public void Referenced_table_altered()
    {
        var old = SampleCatalogueSnapshot();
        using var ws = Migrated(old, Seed);
        var products = Rows(ws, "catalogue_product");
        var brands = Rows(ws, "catalogue_brand");

        var plan = Alter(ws, old, BrandChanged(old));
        Assert.Equal("0002_alter_brand.sql", plan.Script!.FileName);

        AssertRows(Expected(brands, added: "country"), Rows(ws, "catalogue_brand"));
        AssertRows(products, Rows(ws, "catalogue_product"));
        using var c = ws.Provider.Connections.Open();
        Assert.Equal(0, c.ExecuteScalar<long>("SELECT COUNT(*) FROM pragma_foreign_key_check"));
        Assert.Equal(2, c.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM catalogue_brand b WHERE EXISTS (SELECT 1 FROM catalogue_product p WHERE p.brand_id = b.id)"));
        Assert.ThrowsAny<System.Data.Common.DbException>(() => c.Execute(
            "INSERT INTO catalogue_product (sku, name, brand_id, category_id, price, warranty_months, status) VALUES ('X', 'New', 999, 1, 1, 1, 'Draft')"));
        Assert.True(c.ExecuteScalar<long>("INSERT INTO catalogue_brand (name) VALUES ('Third') RETURNING id") > 2);
    }

    /// <summary>The sample catalogue whose Product <c>category</c> is still an enum of the category names.</summary>
    private static ModelSnapshot EnumCategory(ModelSnapshot sample) => Changed(sample, "Catalogue.Product", fields =>
        fields.Select(f => f.Name == "category"
            ? new FieldDef("category", FieldType.Enum, Naming.Column("category"), f.Label, required: true,
                enumValues: ["Audio", "Video", "Gaming"])
            : f));

    [Fact]
    public void Placeholder_replaced()
    {
        var sample = SampleCatalogueSnapshot();
        var old = EnumCategory(sample);
        using var ws = Migrated(old,
            "INSERT INTO catalogue_brand (id, name) VALUES (1, 'Lumina');\n" +
            "INSERT INTO catalogue_category (id, name) VALUES (4, 'Video'), (7, 'Gaming'), (9, 'Audio');\n" +
            "INSERT INTO catalogue_product (id, deleted_at, sku, name, brand_id, category, price, warranty_months, status) VALUES " +
            "(1, NULL, 'A', 'Speaker', 1, 'Audio', 1, 1, 'Draft'), (2, '2026-10-29 10:00:00.000', 'B', 'TV', 1, 'Video', 1, 1, 'Draft'), " +
            "(3, NULL, 'C', 'Console', 1, 'Gaming', 1, 1, 'Draft'), (4, NULL, 'D', 'Headphones', 1, 'Audio', 1, 1, 'Draft');");

        // "Enum changed to a reference": a review placeholder, so the runner refuses the script and applies nothing.
        var plan = ScriptWriter.Plan(ws.Provider, ws.SqliteDir, old, sample);
        Assert.Equal(["Catalogue.Product.category: enum to ref"], plan.Review);
        var script = plan.Script!;
        const string Call = "karu_review('Catalogue.Product.category: enum to ref', \"category\")";
        Assert.Contains(Call, script.Content);
        ScriptWriter.Write(ws.SqliteDir, script);
        var refused = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.Equal(MigrationFailureKind.Unreviewed, refused.Failure!.Kind);
        Assert.Contains(script.FileName, refused.Failure.Message);
        Assert.Empty(refused.Applied);
        using (var c = ws.Provider.Connections.Open())
            Assert.Equal(1, c.ExecuteScalar<long>("SELECT COUNT(*) FROM karu_migrations"));

        // The reviewer's lookup of the category id by name replaces the call.
        ws.AddScript(script.FileName, script.Content.Replace(Call,
            "(SELECT c.\"id\" FROM \"catalogue_category\" c WHERE c.\"name\" = \"category\")"));
        var r = new MigrationRunner(ws.Provider).Migrate(ws.SqliteDir);
        Assert.True(r.Succeeded, r.Failure?.Message);
        Assert.Equal([script.FileName], r.Applied);

        var rows = Rows(ws, "catalogue_product");
        Assert.Equal([1L, 2L, 3L, 4L], rows.Select(p => (long)p["id"]!));
        Assert.Equal([9L, 4L, 7L, 9L], rows.Select(p => (long)p["category_id"]!));
        Assert.All(rows, p => Assert.False(p.ContainsKey("category")));
        using var check = ws.Provider.Connections.Open();
        Assert.Equal(0, check.ExecuteScalar<long>("SELECT COUNT(*) FROM pragma_foreign_key_check"));
        Assert.Equal("catalogue_category", check.ExecuteScalar<string>(
            "SELECT \"table\" FROM pragma_foreign_key_list('catalogue_product') WHERE \"from\" = 'category_id'"));
    }
}
