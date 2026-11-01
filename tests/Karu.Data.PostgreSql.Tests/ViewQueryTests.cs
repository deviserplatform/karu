using System.Data.Common;
using System.Text.Json;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-views design D7 parity hazards, PostgreSQL part: same code-built model, data and expectations as the SQLite
/// project's ViewQueryTests; each test runs in a fresh schema.
/// </summary>
public class ViewQueryTests
{
    private static void Run(Action<ViewShop.Data> test)
    {
        using var schema = new PgSchema();
        using (var c = schema.Open())
            foreach (var e in ViewShop.Entities)
                TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(schema.Provider.Ddl.Render)));
        test(new ViewShop.Data(new RecordService(schema.Provider, ViewShop.Model), schema.Provider, schema.Open));
    }

    [PostgresFact] public void Case_folding_is_ascii_only() => Run(ViewShop.Case_folding_is_ascii_only);
    [PostgresFact] public void Null_under_not_and_ne_is_not_true() => Run(ViewShop.Null_under_not_and_ne);
    [PostgresFact] public void In_on_an_enum_and_isNull_on_an_optional_reference() => Run(ViewShop.In_on_enum_and_isNull_on_reference);
    [PostgresFact] public void Reference_path_excludes_rows_without_the_reference() => Run(ViewShop.Reference_path_excludes_rows_without_the_reference);
    [PostgresFact] public void Decimal_compare_at_the_boundary() => Run(ViewShop.Decimal_compare);
    [PostgresFact] public void View_plus_filter_plus_sort() => Run(ViewShop.View_filter_and_sort);
    [PostgresFact] public void Soft_deleted_rows_stay_hidden_in_a_view() => Run(ViewShop.Soft_deleted_rows_stay_hidden);
    [PostgresFact] public void Quote_in_a_view_value_is_data() => Run(ViewShop.Quote_in_a_view_value_is_data);
}

/// <summary>The fixture model, data and expectations of the view parity tests (copied in the other provider's project;
/// keep the two in step).</summary>
internal static class ViewShop
{
    internal sealed record Data(RecordService Service, IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("vshop", entity, name), required: required, unique: unique,
            enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target, bool required = false) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("vshop", entity, name), required: required,
            target: new ReferenceTarget("Vshop." + target, Naming.Table("vshop", target)));

    public static readonly EntityDef Brand = new("vshop", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    public static readonly EntityDef Product = new("vshop", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        Ref("Product", "brand", "Brand"),
        F("Product", "price", FieldType.Decimal),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
        F("Product", "grade", FieldType.Enum, values: ["A", "B", "C"]),
    ]);

    public static EntityDef[] Entities => [Brand, Product];

    private static readonly string[] Select = ["sku", "name", "brand.name", "price", "status", "grade"];
    public static readonly QueryDef AllProducts = new("AllProducts", "vshop", "Vshop.Product", Select, null, [new OrderDef("sku")]);
    public static readonly QueryDef ByName = new("ByName", "vshop", "Vshop.Product", Select, null, [new OrderDef("name")]);
    public static readonly QueryDef NotDiscontinued = new("NotDiscontinued", "vshop", "Vshop.Product", Select,
        new CondNot(new CondCompare("status", CondOp.Eq, "Discontinued")), [new OrderDef("sku")]);
    public static readonly QueryDef AllBrands = new("AllBrands", "vshop", "Vshop.Brand", ["name"], null, [new OrderDef("name")]);

    public static readonly AppModel Model = new("vshop", "Vshop",
        [new FeatureDef("vshop", "Vshop", [Brand, Product], [AllProducts, ByName, NotDiscontinued, AllBrands])],
        new DataSourceDef("default", "sqlite", null));

    public static readonly string[] Allowed = ["sku", "name", "brand", "brand.name", "price", "status", "grade"];

    private static CondCompare C(string path, CondOp op, object? value) => new(path, op, value);

    private static long Create(Data d, EntityDef entity, object body)
    {
        var r = d.Service.Create(entity, JsonSerializer.SerializeToElement(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private static long NewBrand(Data d, string name) => Create(d, Brand, new { name });

    private static long NewProduct(Data d, string sku, long? brand = null, string status = "Active", string? price = null,
        string? grade = null, string? name = null) =>
        Create(d, Product, new { sku, name = name ?? "Name " + sku, brand, price, status, grade });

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

    private static QueryResult Run(Data d, QueryDef query, ConditionDef? view, string[]? filters = null, string? sort = null,
        string? dir = null, string? size = null, IReadOnlyList<string>? allowed = null) =>
        d.Service.Query(query, new ListRequest(Size: size, Sort: sort, Dir: dir)
        {
            View = view,
            Filters = filters ?? [],
            AllowedFilters = allowed ?? Allowed,
        });

    private static List<string> Valid(QueryResult r, string key = "sku")
    {
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal(r.Items.Count, r.Total);
        return r.Items.Select(i => (string)i[key]!).ToList();
    }

    private static List<string> Skus(Data d, QueryDef query, ConditionDef? view, params string[] filters) =>
        Valid(Run(d, query, view, filters));

    /// <summary>data-api "Non-ASCII text in a view": contains and startsWith fold ASCII letters only.</summary>
    public static void Case_folding_is_ascii_only(Data d)
    {
        NewBrand(d, "Ålesund");
        NewBrand(d, "alesund");
        string[] allowed = ["name"];
        Assert.Equal(["alesund"], Valid(Run(d, AllBrands, C("name", CondOp.Contains, "ALE"), allowed: allowed), "name"));
        Assert.Equal(["Ålesund"], Valid(Run(d, AllBrands, C("name", CondOp.StartsWith, "Å"), allowed: allowed), "name"));
        Assert.Empty(Valid(Run(d, AllBrands, C("name", CondOp.StartsWith, "å"), allowed: allowed), "name"));
        Assert.Equal(["alesund"], Valid(Run(d, AllBrands, C("name", CondOp.StartsWith, "AL"), allowed: allowed), "name"));
    }

    /// <summary>data-api "Not over a null field": `not` and `ne` over a null field are not true.</summary>
    public static void Null_under_not_and_ne(Data d)
    {
        NewProduct(d, "A", grade: "A");
        NewProduct(d, "B", grade: "B");
        NewProduct(d, "N");
        Assert.Equal(["A"], Skus(d, AllProducts, new CondNot(C("grade", CondOp.Eq, "B"))));
        Assert.Equal(["A"], Skus(d, AllProducts, C("grade", CondOp.Ne, "B")));
        Assert.Equal(["A", "B"], Skus(d, AllProducts, new CondNot(C("grade", CondOp.IsNull, null))));
        Assert.Equal(["N"], Skus(d, AllProducts, C("grade", CondOp.IsNull, null)));
        Assert.Equal(["A"], Skus(d, AllProducts, new CondNot(C("grade", CondOp.In, new object[] { "B", "C" }))));
    }

    /// <summary>`in` on an enum and `isNull` on an optional reference.</summary>
    public static void In_on_enum_and_isNull_on_reference(Data d)
    {
        var b = NewBrand(d, "Lumina");
        NewProduct(d, "D1", b, "Draft");
        NewProduct(d, "A1", null, "Active");
        NewProduct(d, "X1", b, "Discontinued");
        NewProduct(d, "D2", null, "Draft");
        Assert.Equal(["A1", "D1", "D2"], Skus(d, AllProducts, C("status", CondOp.In, new object[] { "Draft", "Active" })));
        Assert.Equal(["A1", "D2"], Skus(d, AllProducts, C("brand", CondOp.IsNull, null)));
        Assert.Equal(["D1", "X1"], Skus(d, AllProducts, new CondNot(C("brand", CondOp.IsNull, null))));
        Assert.Equal(["D2"], Skus(d, AllProducts, new CondAll([
            C("status", CondOp.In, new object[] { "Draft", "Active" }), C("brand", CondOp.IsNull, null), C("status", CondOp.Eq, "Draft")])));
        Assert.Equal(["A1", "D1", "D2", "X1"], Skus(d, AllProducts, new CondAny([
            C("status", CondOp.Eq, "Discontinued"), C("status", CondOp.In, new object[] { "Draft", "Active" })])));
    }

    /// <summary>A reference path in a view joins the target; a product without a brand never matches it.</summary>
    public static void Reference_path_excludes_rows_without_the_reference(Data d)
    {
        var lumina = NewBrand(d, "Lumina");
        var sonora = NewBrand(d, "Sonora");
        NewProduct(d, "L1", lumina);
        NewProduct(d, "S1", sonora);
        NewProduct(d, "NB");
        Assert.Equal(["L1"], Skus(d, AllProducts, C("brand.name", CondOp.StartsWith, "Lu")));
        Assert.Equal(["L1"], Skus(d, AllProducts, C("brand.name", CondOp.StartsWith, "lu")));
        Assert.Equal(["S1"], Skus(d, AllProducts, new CondNot(C("brand.name", CondOp.StartsWith, "Lu"))));
        Assert.Equal(["S1"], Skus(d, AllProducts, C("brand.name", CondOp.Ne, "Lumina")));
        var row = Assert.Single(Run(d, AllProducts, C("brand.name", CondOp.Eq, "Lumina")).Items);
        Assert.Equal("Lumina", row["brand.name"]);
    }

    /// <summary>Decimal comparison at the boundary, as decimal values from the model.</summary>
    public static void Decimal_compare(Data d)
    {
        NewProduct(d, "AT", price: "1299.00");
        NewProduct(d, "BELOW", price: "1298.99");
        NewProduct(d, "NONE");
        Assert.Equal(["AT"], Skus(d, AllProducts, C("price", CondOp.Ge, 1299.00m)));
        Assert.Equal(["AT"], Skus(d, AllProducts, C("price", CondOp.Ge, 1299m)));
        Assert.Equal(["AT"], Skus(d, AllProducts, C("price", CondOp.Eq, 1299.00m)));
        Assert.Equal(["BELOW"], Skus(d, AllProducts, C("price", CondOp.Lt, 1299.00m)));
        Assert.Equal(["AT", "BELOW"], Skus(d, AllProducts, C("price", CondOp.Ge, 1298.99m)));
        Assert.Equal(["AT", "BELOW"], Skus(d, AllProducts, C("price", CondOp.Ne, 1m)));
        Assert.Equal(["BELOW"], Skus(d, AllProducts, C("price", CondOp.In, new object[] { 1298.99m, 5m })));
    }

    /// <summary>View, user filter and sort together give the same rows and order; a filter cannot widen the view
    /// (data-api "Filter cannot widen a view").</summary>
    public static void View_filter_and_sort(Data d)
    {
        var b = NewBrand(d, "Lumina");
        NewProduct(d, "TV-55-OLED", b, "Active", name: "OLED 55");
        NewProduct(d, "TV-65-OLED", b, "Draft", name: "OLED 65");
        NewProduct(d, "TV-32-LCD", b, "Draft", name: "LCD 32");
        NewProduct(d, "SB-200", b, "Draft", name: "Soundbar 200");
        NewProduct(d, "TV-99-X", b, "Discontinued", name: "Zenith 99");
        var drafts = C("status", CondOp.Eq, "Draft");
        Assert.Equal(["TV-32-LCD", "TV-65-OLED", "SB-200"], Skus(d, ByName, drafts));
        Assert.Equal(["TV-32-LCD", "TV-65-OLED"], Skus(d, ByName, drafts, "sku:startsWith:tv"));
        var draftOrActive = C("status", CondOp.In, new object[] { "Draft", "Active" });
        Assert.Equal(["TV-65-OLED", "TV-55-OLED", "TV-32-LCD"],
            Valid(Run(d, ByName, draftOrActive, ["sku:startsWith:tv"], sort: "name", dir: "desc")));
        Assert.Equal(["TV-32-LCD", "TV-55-OLED", "TV-65-OLED"],
            Valid(Run(d, ByName, draftOrActive, ["sku:startsWith:tv"], sort: "sku")));
        Assert.Empty(Skus(d, ByName, drafts, "status:eq:Active"));
        Assert.Empty(Skus(d, NotDiscontinued, C("status", CondOp.Eq, "Discontinued")));
        Assert.Equal(["TV-65-OLED"], Skus(d, NotDiscontinued, draftOrActive, "sku:startsWith:tv", "name:contains:65"));

        var paged = Run(d, ByName, drafts, size: "2");
        Assert.True(paged.IsValid, string.Join("; ", paged.Errors));
        Assert.Equal(3, paged.Total);
        Assert.Equal(["TV-32-LCD", "TV-65-OLED"], paged.Items.Select(i => (string)i["sku"]!));
    }

    /// <summary>data-api "Deleted records stay hidden in a view".</summary>
    public static void Soft_deleted_rows_stay_hidden(Data d)
    {
        var b = NewBrand(d, "Lumina");
        NewProduct(d, "TV-65-OLED", b, "Draft");
        NewProduct(d, "SB-200", b, "Draft");
        var gone = NewProduct(d, "TV-75-OLED", b, "Draft");
        NewProduct(d, "TV-55-OLED", b, "Active");
        SoftDelete(d, Product, gone);
        var drafts = C("status", CondOp.Eq, "Draft");
        var r = Run(d, AllProducts, drafts);
        Assert.Equal(["SB-200", "TV-65-OLED"], Valid(r));
        Assert.Equal(2, r.Total);
        Assert.Empty(Skus(d, AllProducts, drafts, "sku:eq:TV-75-OLED"));
        Assert.Empty(Skus(d, AllProducts, C("sku", CondOp.Eq, "TV-75-OLED")));
        var paged = Run(d, AllProducts, drafts, size: "1");
        Assert.Equal(2, paged.Total);
        Assert.Single(paged.Items);
    }

    /// <summary>A quoted view value is data, never SQL.</summary>
    public static void Quote_in_a_view_value_is_data(Data d)
    {
        NewProduct(d, "A");
        NewProduct(d, "Q", name: "'; DROP TABLE x; --");
        Assert.Equal(["Q"], Skus(d, AllProducts, C("name", CondOp.Eq, "'; DROP TABLE x; --")));
        Assert.Empty(Skus(d, AllProducts, C("name", CondOp.Eq, "' OR '1'='1")));
        Assert.Equal(["A", "Q"], Skus(d, AllProducts, null));
    }
}
