using System.Text.Json;
using Karu.Data.Migrations;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.PostgreSql.Tests.Migrations;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>Port of the SQLite ReferenceRecordServiceTests: RecordService over TestSupport.Catalogue on a migrated PostgreSQL schema.</summary>
public class ReferenceRecordServiceTests : IDisposable
{
    private readonly MigrationTestSupport.Workspace _ws = new();
    private readonly AppModel _model = TestSupport.Catalogue();
    private readonly RecordService _service;

    public ReferenceRecordServiceTests()
    {
        var snapshot = ModelSnapshot.From(_model.Entities);
        var plan = ScriptWriter.Plan(_ws.Provider, _ws.PostgreSqlDir, ModelSnapshot.Empty, snapshot);
        ScriptWriter.Write(_ws.PostgreSqlDir, plan.Script!);
        Assert.True(new MigrationRunner(_ws.Provider).Migrate(_ws.PostgreSqlDir).Succeeded);
        _service = new RecordService(_ws.Provider, _model);
    }

    public void Dispose() => _ws.Dispose();

    private EntityDef E(string name) => _model.FindEntity("Catalogue." + name)!;
    private QueryDef Q(string name) => _model.FindQuery("catalogue", name)!;

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;

    private long Create(string entity, string json)
    {
        var r = _service.Create(E(entity), Json(json));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private long Brand(string name) => Create("Brand", $$"""{"name":"{{name}}"}""");

    private long Product(string sku, string name, long brand, long? category = null, string price = "10.00", string status = "Draft") =>
        Create("Product", $$"""{"sku":"{{sku}}","name":"{{name}}","brand":{{brand}},"category":{{(category is null ? "null" : category.ToString())}},"price":"{{price}}","status":"{{status}}"}""");

    private void SoftDelete(string table, long id)
    {
        using var c = _ws.Provider.Connections.Open();
        TestSupport.Exec(c, $"UPDATE \"{table}\" SET \"deleted_at\" = '2026-10-29T10:00:00.000Z' WHERE \"id\" = {id}");
    }

    private int Count(string table)
    {
        using var c = _ws.Provider.Connections.Open();
        return Convert.ToInt32(TestSupport.Scalar(c, $"SELECT COUNT(*) FROM \"{table}\""));
    }

    [PostgresFact]
    public void Reference_is_read_as_RefValue_and_written_as_id_and_display()
    {
        var lumina = Brand("Lumina");
        var created = _service.Create(E("Product"), Json($$"""{"sku":"TV","name":"TV","brand":{{lumina}},"price":"1299"}"""));
        Assert.True(created.IsValid);
        Assert.Equal(new RefValue(lumina, "Lumina"), created.Record!["brand"]);
        Assert.Null(created.Record["category"]);

        var item = Assert.Single(_service.List(E("Product"), new ListRequest()).Items);
        Assert.Equal(
            $$"""{"id":1,"sku":"TV","name":"TV","brand":{"id":{{lumina}},"display":"Lumina"},"category":null,"price":"1299.00","status":null}""",
            JsonSerializer.Serialize(RecordJson.ToJson(E("Product"), item)));
    }

    [PostgresFact]
    public void Category_without_parent_is_null()
    {
        var tv = Create("Category", """{"name":"Televisions"}""");
        Create("Category", $$"""{"name":"OLED","parent":{{tv}}}""");
        var items = _service.List(E("Category"), new ListRequest()).Items;
        Assert.Null(items[0]["parent"]);
        Assert.Equal(new RefValue(tv, "Televisions"), items[1]["parent"]);
    }

    [PostgresFact]
    public void Nulls_sort_first_ascending_and_last_descending_as_on_sqlite()
    {
        var tv = Create("Category", """{"name":"Televisions"}""");
        Create("Category", $$"""{"name":"OLED","parent":{{tv}}}""");
        var asc = _service.List(E("Category"), new ListRequest(Sort: "parent", Dir: "asc")).Items;
        Assert.Equal(["Televisions", "OLED"], asc.Select(i => (string)i["name"]!).ToList());
        var desc = _service.List(E("Category"), new ListRequest(Sort: "parent", Dir: "desc")).Items;
        Assert.Equal(["OLED", "Televisions"], desc.Select(i => (string)i["name"]!).ToList());
    }

    [PostgresFact]
    public void Text_sorts_in_byte_order_as_on_sqlite()
    {
        foreach (var name in new[] { "lumen", "Zebra", "LUMINA", "Ärger", "ab" }) Brand(name);
        var items = _service.List(E("Brand"), new ListRequest(Sort: "name")).Items;
        Assert.Equal(["LUMINA", "Zebra", "ab", "lumen", "Ärger"], items.Select(i => (string)i["name"]!).ToList());
    }

    [PostgresFact]
    public void Unknown_brand_is_a_reference_error_and_inserts_nothing()
    {
        var r = _service.Create(E("Product"), Json("""{"sku":"X","name":"X","brand":999}"""));
        Assert.Equal(new FieldError("brand", "reference", "Brand 999 does not exist."), Assert.Single(r.Errors));
        Assert.Equal(0, Count("catalogue_product"));
    }

    [PostgresFact]
    public void Deleted_brand_is_a_reference_error()
    {
        var brand = Brand("Lumen");
        SoftDelete("catalogue_brand", brand);
        var r = _service.Create(E("Product"), Json($$"""{"sku":"X","name":"X","brand":{{brand}}}"""));
        Assert.Equal("reference", Assert.Single(r.Errors, e => e.Field == "brand").Code);
    }

    [PostgresTheory]
    [InlineData("\"Lumina\"")]
    [InlineData("1.5")]
    [InlineData("{\"id\":1}")]
    public void Reference_that_is_not_an_integer_is_a_type_error(string value)
    {
        var r = _service.Create(E("Product"), Json($$"""{"sku":"X","name":"X","brand":{{value}}}"""));
        Assert.Equal("type", Assert.Single(r.Errors).Code);
    }

    [PostgresFact]
    public void Reference_errors_are_collected_with_the_other_errors_in_field_order()
    {
        var brand = Brand("Lumina");
        var r = _service.Create(E("Product"),
            Json($$"""{"name":"X","brand":{{brand}},"category":999,"price":"9.999","status":"Toys"}"""));
        Assert.Equal(["sku", "category", "price", "status"], r.Errors.Select(e => e.Field).ToList());
        Assert.Equal("reference", r.Errors[1].Code);
        Assert.Equal(0, Count("catalogue_product"));
    }

    private (long Lumina, long Sonora) SeedProducts()
    {
        var lumina = Brand("Lumina");
        var sonora = Brand("Sonora");
        Product("B", "Beta", lumina, status: "Active", price: "1299");
        Product("A", "Alpha", sonora, status: "Draft");
        Product("G", "Gamma", sonora, status: "Active");
        return (lumina, sonora);
    }

    [PostgresFact]
    public void Active_products_rows_are_keyed_by_path()
    {
        SeedProducts();
        var r = _service.Query(Q("ActiveProducts"), new ListRequest());
        Assert.True(r.IsValid);
        Assert.Equal(2, r.Total);
        Assert.Equal(["Beta", "Gamma"], r.Items.Select(i => (string)i["name"]!).ToList());
        var first = r.Items[0];
        Assert.Equal(["id", "sku", "name", "brand.name", "category.name", "price", "status"], first.Keys.ToList());
        Assert.Equal("Lumina", first["brand.name"]);
        Assert.IsType<long>(first["id"]);
    }

    [PostgresFact]
    public void Unset_reference_on_a_path_is_null()
    {
        var tv = Create("Category", """{"name":"Televisions"}""");
        var brand = Brand("Lumina");
        Product("T", "TV", brand, tv);
        var row = Assert.Single(_service.Query(Q("ProductTree"), new ListRequest()).Items);
        Assert.Null(row["category.parent.name"]);
        Assert.Null(RecordJson.ToJson(row)["category.parent.name"]);
    }

    [PostgresFact]
    public void Decimal_in_a_query_row_is_a_string_and_a_selected_reference_is_an_object()
    {
        var (lumina, _) = SeedProducts();
        var rows = _service.Query(Q("AllProducts"), new ListRequest()).Items;
        var beta = rows.Single(i => (string)i["name"]! == "Beta");
        Assert.Equal("1299.00", RecordJson.ToJson(beta)["price"]);

        var expensive = _service.Query(Q("Expensive"), new ListRequest()).Items; // category is unset: no rows
        Assert.Empty(expensive);
        var tv = Create("Category", """{"name":"Televisions"}""");
        Product("X", "Xenon", lumina, tv, "500");
        var row = Assert.Single(_service.Query(Q("Expensive"), new ListRequest()).Items);
        Assert.Equal("""{"id":4,"name":"Xenon","price":"500.00","brand":{"id":1,"display":"Lumina"}}""",
            JsonSerializer.Serialize(RecordJson.ToJson(row)));
    }

    [PostgresFact]
    public void Query_sort_must_be_a_selected_path()
    {
        var r = _service.Query(Q("AllProducts"), new ListRequest(Sort: "id"));
        Assert.Equal("sort", Assert.Single(r.Errors).Field);
        SeedProducts();
        var sorted = _service.Query(Q("AllProducts"), new ListRequest(Sort: "brand.name", Dir: "desc"));
        Assert.Equal(["Alpha", "Gamma", "Beta"], sorted.Items.Select(i => (string)i["name"]!).ToList());
    }

    [PostgresFact]
    public void Lookup_returns_live_records_by_display_text_with_total()
    {
        var sonora = Brand("Sonora");
        var lumina = Brand("Lumina");
        SoftDelete("catalogue_brand", Brand("Lumen"));
        var r = _service.Lookup(E("Brand"), null, null);
        Assert.Equal([new RefValue(lumina, "Lumina"), new RefValue(sonora, "Sonora")], r.Items);
        Assert.Equal(2, r.Total);

        Assert.Equal(["Lumina"], _service.Lookup(E("Brand"), "lum", null).Items.Select(i => i.Display).ToList());
        Assert.Equal("size", Assert.Single(_service.Lookup(E("Brand"), null, "500").Errors).Field);
    }

    [PostgresFact]
    public void Deleted_product_is_missing_from_list_query_and_lookup()
    {
        var brand = Brand("Lumina");
        Product("1", "One", brand);
        var two = Product("2", "Two", brand);
        Product("3", "Three", brand);
        SoftDelete("catalogue_product", two);
        Assert.Equal(2, _service.List(E("Product"), new ListRequest()).Total);
        Assert.Equal(2, _service.Query(Q("AllProducts"), new ListRequest()).Total);
        Assert.Equal(["One", "Three"], _service.Lookup(E("Product"), null, null).Items.Select(i => i.Display).ToList());
    }
}
