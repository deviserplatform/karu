using System.Data.Common;
using System.Text.Json;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// data-api "User filter results on every provider", PostgreSQL part (design D7 parity hazards). Same code-built model,
/// data and expectations as the SQLite project's UserFilterQueryTests; each test runs in a fresh schema.
/// </summary>
public class UserFilterQueryTests
{
    private static void Run(Action<Shop.Data> test)
    {
        using var schema = new PgSchema();
        using (var c = schema.Open())
            foreach (var e in new[] { Shop.Brand, Shop.Category, Shop.Product })
                TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(schema.Provider.Ddl.Render)));
        test(new Shop.Data(new RecordService(schema.Provider, Shop.Model), schema.Provider, schema.Open));
    }

    [PostgresFact] public void Two_filters_are_anded() => Run(Shop.Two_filters_are_anded);
    [PostgresFact] public void Reference_eq_returns_the_products_of_that_brand() => Run(Shop.Reference_eq);
    [PostgresFact] public void Contains_folds_ascii_letters_only() => Run(Shop.Contains_folds_ascii_only);
    [PostgresFact] public void IsNull_on_an_optional_reference_and_an_optional_string() => Run(Shop.IsNull_on_optional_fields);
    [PostgresFact] public void Decimal_ge_at_the_boundary() => Run(Shop.Decimal_boundary);
    [PostgresFact] public void Datetime_ge_against_fractional_seconds() => Run(Shop.Datetime_fraction);
    [PostgresFact] public void Filter_and_sort_on_a_nullable_reference() => Run(Shop.Filter_and_sort_on_nullable_reference);
    [PostgresFact] public void Filter_cannot_reveal_a_soft_deleted_row_or_widen_where() => Run(Shop.Cannot_widen);
    [PostgresFact] public void Quote_in_a_filter_value_is_data() => Run(Shop.Quote_is_data);
    [PostgresFact] public void Invalid_filters_are_errors_on_f() => Run(Shop.Invalid_filters);
}

/// <summary>The fixture model, data and expectations of the parity tests (copied from the SQLite project; keep the two in step).</summary>
internal static class Shop
{
    internal sealed record Data(RecordService Service, IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("shop", entity, name), required: required, unique: unique,
            enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target, bool required = false) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("shop", entity, name), required: required,
            target: new ReferenceTarget("Shop." + target, Naming.Table("shop", target)));

    public static readonly EntityDef Brand = new("shop", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    public static readonly EntityDef Category = new("shop", "Category", [F("Category", "name", FieldType.String, required: true)]);
    public static readonly EntityDef Product = new("shop", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        Ref("Product", "brand", "Brand", required: true),
        Ref("Product", "category", "Category"),
        F("Product", "price", FieldType.Decimal),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
        F("Product", "placedAt", FieldType.DateTime),
        F("Product", "note", FieldType.String),
    ]);

    private static readonly string[] Select = ["sku", "name", "brand.name", "category.name", "price", "status", "placedAt", "note"];
    public static readonly QueryDef AllProducts = new("AllProducts", "shop", "Shop.Product", Select, null, [new OrderDef("sku")]);
    public static readonly QueryDef ActiveProducts = new("ActiveProducts", "shop", "Shop.Product", Select,
        new CondCompare("status", CondOp.Eq, "Active"), [new OrderDef("sku")]);
    public static readonly QueryDef AllBrands = new("AllBrands", "shop", "Shop.Brand", ["name"], null, [new OrderDef("name")]);

    public static readonly AppModel Model = new("shop", "Shop",
        [new FeatureDef("shop", "Shop", [Brand, Category, Product], [AllProducts, ActiveProducts, AllBrands])],
        new DataSourceDef("default", "postgresql", null));

    public static readonly string[] Allowed = ["sku", "name", "brand", "category", "price", "status", "placedAt", "note"];

    private static long Create(Data d, EntityDef entity, object body)
    {
        var r = d.Service.Create(entity, JsonSerializer.SerializeToElement(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private static long NewBrand(Data d, string name) => Create(d, Brand, new { name });
    private static long NewCategory(Data d, string name) => Create(d, Category, new { name });

    private static long NewProduct(Data d, string sku, long brand, string status = "Active", long? category = null,
        string? price = null, string? placedAt = null, string? note = null) =>
        Create(d, Product, new { sku, name = "Name " + sku, brand, category, price, status, placedAt, note });

    private static void SoftDelete(Data d, EntityDef entity, long id)
    {
        using var c = d.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"UPDATE \"{entity.Table}\" SET \"deleted_at\" = @d WHERE \"id\" = @id";
        Param(cmd, "@d", d.Provider.Values.ToDb(entity.DeletedAt, new DateTime(2026, 10, 29, 10, 0, 0, DateTimeKind.Utc)));
        Param(cmd, "@id", id);
        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    private static void Param(DbCommand cmd, string name, object? value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value ?? DBNull.Value;
        cmd.Parameters.Add(p);
    }

    private static QueryResult Run(Data d, QueryDef query, string[] filters, string? sort = null, string? dir = null,
        IReadOnlyList<string>? allowed = null)
    {
        var r = d.Service.Query(query, new ListRequest(Sort: sort, Dir: dir) { Filters = filters, AllowedFilters = allowed ?? Allowed });
        return r;
    }

    private static List<string> Skus(Data d, QueryDef query, params string[] filters) => Valid(Run(d, query, filters), "sku");

    private static List<string> Valid(QueryResult r, string key)
    {
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal(r.Items.Count, r.Total);
        return r.Items.Select(i => (string)i[key]!).ToList();
    }

    public static void Two_filters_are_anded(Data d)
    {
        var b = NewBrand(d, "Lumina");
        NewProduct(d, "TV-55-OLED", b, "Active");
        NewProduct(d, "TV-65-OLED", b, "Draft");
        NewProduct(d, "SB-200", b, "Active");
        var r = Run(d, AllProducts, ["sku:startsWith:tv", "status:eq:Active"]);
        Assert.Equal(["TV-55-OLED"], Valid(r, "sku"));
        Assert.Equal(1, r.Total);
    }

    public static void Reference_eq(Data d)
    {
        var lumina = NewBrand(d, "Lumina");
        var sonora = NewBrand(d, "Sonora");
        NewProduct(d, "A", lumina);
        NewProduct(d, "B", sonora);
        NewProduct(d, "C", lumina);
        Assert.Equal(["A", "C"], Skus(d, AllProducts, $"brand:eq:{lumina}"));
        Assert.Equal(["B"], Skus(d, AllProducts, $"brand:eq:{sonora}"));
        Assert.Empty(Skus(d, AllProducts, "brand:eq:999"));
    }

    public static void Contains_folds_ascii_only(Data d)
    {
        NewBrand(d, "Ålesund");
        NewBrand(d, "alesund");
        var r = Run(d, AllBrands, ["name:contains:ALE"], allowed: ["name"]);
        Assert.Equal(["alesund"], Valid(r, "name"));
        Assert.Equal(["Ålesund"], Valid(Run(d, AllBrands, ["name:startsWith:Å"], allowed: ["name"]), "name"));
        Assert.Empty(Valid(Run(d, AllBrands, ["name:startsWith:å"], allowed: ["name"]), "name"));
    }

    public static void IsNull_on_optional_fields(Data d)
    {
        var b = NewBrand(d, "Lumina");
        var tv = NewCategory(d, "Televisions");
        NewProduct(d, "A", b, category: tv, note: "boxed");
        NewProduct(d, "B", b);
        NewProduct(d, "C", b, category: tv);
        NewProduct(d, "D", b, note: "loose");
        Assert.Equal(["B", "D"], Skus(d, AllProducts, "category:isNull:true"));
        Assert.Equal(["A", "C"], Skus(d, AllProducts, "category:isNull:false"));
        Assert.Equal(["B", "C"], Skus(d, AllProducts, "note:isNull:true"));
        Assert.Equal(["A", "D"], Skus(d, AllProducts, "note:isNull:false"));
        Assert.Equal(["B"], Skus(d, AllProducts, "category:isNull:true", "note:isNull:true"));
    }

    public static void Decimal_boundary(Data d)
    {
        var b = NewBrand(d, "Lumina");
        NewProduct(d, "AT", b, price: "1299.00");
        NewProduct(d, "BELOW", b, price: "1298.99");
        NewProduct(d, "NONE", b);
        Assert.Equal(["AT"], Skus(d, AllProducts, "price:ge:1299.00"));
        Assert.Equal(["AT"], Skus(d, AllProducts, "price:ge:1299"));
        Assert.Equal(["AT"], Skus(d, AllProducts, "price:eq:1299.00"));
        Assert.Equal(["BELOW"], Skus(d, AllProducts, "price:lt:1299.00"));
        Assert.Equal(["AT", "BELOW"], Skus(d, AllProducts, "price:ge:1298.99"));
        Assert.Equal(["AT", "BELOW"], Skus(d, AllProducts, "price:ne:1"));
    }

    public static void Datetime_fraction(Data d)
    {
        var b = NewBrand(d, "Lumina");
        NewProduct(d, "HALF", b, placedAt: "2026-10-01T09:00:00.500Z");
        NewProduct(d, "BEFORE", b, placedAt: "2026-10-01T08:59:59.999Z");
        NewProduct(d, "EXACT", b, placedAt: "2026-10-01T11:00:00+02:00");
        Assert.Equal(["EXACT", "HALF"], Skus(d, AllProducts, "placedAt:ge:2026-10-01T09:00:00Z"));
        Assert.Equal(["HALF"], Skus(d, AllProducts, "placedAt:gt:2026-10-01T09:00:00Z"));
        Assert.Equal(["HALF"], Skus(d, AllProducts, "placedAt:eq:2026-10-01T09:00:00.500Z"));
        Assert.Equal(["BEFORE"], Skus(d, AllProducts, "placedAt:lt:2026-10-01T11:00:00+02:00"));
        var row = Assert.Single(Run(d, AllProducts, ["placedAt:gt:2026-10-01T09:00:00Z"]).Items);
        Assert.Equal(new DateTime(2026, 10, 1, 9, 0, 0, 500, DateTimeKind.Utc), row["placedAt"]);
    }

    public static void Filter_and_sort_on_nullable_reference(Data d)
    {
        var b = NewBrand(d, "Lumina");
        var audio = NewCategory(d, "Audio");
        var tv = NewCategory(d, "Televisions");
        NewProduct(d, "P1", b, category: tv);
        NewProduct(d, "P2", b);
        NewProduct(d, "P3", b, category: audio);
        NewProduct(d, "P4", b, "Draft", category: audio);
        NewProduct(d, "P5", b, category: tv);
        string[] f = ["status:eq:Active"];
        Assert.Equal(["P2", "P3", "P1", "P5"], Valid(Run(d, AllProducts, f, sort: "category.name"), "sku"));
        Assert.Equal(["P1", "P5", "P3", "P2"], Valid(Run(d, AllProducts, f, sort: "category.name", dir: "desc"), "sku"));
        Assert.Equal(["P3", "P1", "P5"], Valid(Run(d, AllProducts, ["status:eq:Active", "category:isNull:false"], sort: "category.name"), "sku"));
    }

    public static void Cannot_widen(Data d)
    {
        var b = NewBrand(d, "Lumina");
        var gone = NewProduct(d, "TV-55-OLED", b);
        NewProduct(d, "TV-65-OLED", b, "Draft");
        SoftDelete(d, Product, gone);
        Assert.Empty(Skus(d, AllProducts, "sku:eq:TV-55-OLED"));
        Assert.Empty(Skus(d, ActiveProducts, "status:eq:Draft"));
        Assert.Empty(Skus(d, ActiveProducts, "sku:startsWith:TV"));
        Assert.Equal(["TV-65-OLED"], Skus(d, AllProducts, "sku:startsWith:TV"));
    }

    public static void Quote_is_data(Data d)
    {
        var b = NewBrand(d, "Lumina");
        NewProduct(d, "A", b);
        Assert.Empty(Skus(d, AllProducts, "name:contains:'; DROP TABLE x; --"));
        Assert.Empty(Skus(d, AllProducts, "name:eq:' OR '1'='1"));
        Assert.Equal(["A"], Skus(d, AllProducts));
    }

    public static void Invalid_filters(Data d)
    {
        var r = Run(d, AllProducts, ["price", "status:contains:Act", "status:eq:Toys", "id:eq:1"]);
        Assert.False(r.IsValid);
        Assert.Empty(r.Items);
        Assert.Equal(["filterSyntax", "filterOp", "filterValue", "filterNotAllowed"], r.Errors.Select(e => e.Code));
        Assert.All(r.Errors, e => Assert.Equal("f", e.Field));
        var none = d.Service.Query(AllProducts, new ListRequest { Filters = ["sku:eq:x"] });
        Assert.Equal("filterNotAllowed", Assert.Single(none.Errors).Code);
    }
}
