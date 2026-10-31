using System.Text.Json;
using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Sqlite.Tests.Migrations;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests.Records;

public class RecordServiceTests : IDisposable
{
    private readonly MigrationTestSupport.Workspace _ws = new();
    private readonly EntityDef _product = TestSupport.Product();
    private readonly RecordService _service;

    public RecordServiceTests()
    {
        _ws.AddProductMigration();
        Assert.True(new MigrationRunner(_ws.Provider).Migrate(_ws.SqliteDir).Succeeded);
        _service = new RecordService(_ws.Provider, new AppModel("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [_product], [])], new DataSourceDef("default", "sqlite", null)));
    }

    public void Dispose() => _ws.Dispose();

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;

    private static string Body(string sku, string name = "Item", string price = "10.00") =>
        $$"""{"sku":"{{sku}}","name":"{{name}}","brand":"Lumina","category":"Audio","price":"{{price}}","warrantyMonths":12}""";

    private void Seed25()
    {
        for (var i = 1; i <= 25; i++)
        {
            var r = _service.Create(_product, Json(Body($"SKU-{i:00}", $"Item {i:00}", i == 1 ? "1299" : "10")));
            Assert.True(r.IsValid);
        }
    }

    private long Count()
    {
        using var c = _ws.Provider.Connections.Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM catalogue_product");
    }

    [Fact]
    public void Default_list_returns_first_20_by_id_with_total()
    {
        Seed25();
        var r = _service.List(_product, new ListRequest());
        Assert.True(r.IsValid);
        Assert.Equal(20, r.Items.Count);
        Assert.Equal(25, r.Total);
        Assert.Equal(1, r.Page);
        Assert.Equal(20, r.Size);
        var ids = r.Items.Select(i => (long)i["id"]!).ToList();
        Assert.Equal(ids.Order(), ids);
        Assert.Equal(20, ids.Distinct().Count());
    }

    [Fact]
    public void Sorted_second_page_holds_items_11_to_20_descending()
    {
        Seed25();
        var r = _service.List(_product, new ListRequest("2", "10", "name", "desc"));
        Assert.Equal(10, r.Items.Count);
        var expected = Enumerable.Range(1, 25).Select(i => $"Item {i:00}").OrderDescending().Skip(10).Take(10).ToList();
        Assert.Equal(expected, r.Items.Select(i => (string)i["name"]!).ToList());
        Assert.Equal(2, r.Page);
        Assert.Equal(10, r.Size);
    }

    [Fact]
    public void Price_is_a_string_with_scale_digits_in_json()
    {
        Seed25();
        var first = _service.List(_product, new ListRequest()).Items[0];
        var json = RecordJson.ToJson(_product, first);
        Assert.Equal("1299.00", json["price"]);
        Assert.Equal("""{"id":1,"sku":"SKU-01","name":"Item 01","brand":"Lumina","category":"Audio","price":"1299.00","warrantyMonths":12}""",
            JsonSerializer.Serialize(json));
    }

    [Fact]
    public void Invalid_list_parameters_name_each_parameter()
    {
        var r = _service.List(_product, new ListRequest(Size: "500", Sort: "cost", Dir: "up"));
        Assert.False(r.IsValid);
        Assert.Equal(new List<string?> { "size", "sort", "dir" }, r.Errors.Select(e => e.Field).ToList());
    }

    [Fact]
    public void Valid_create_returns_stored_record_and_appears_in_list()
    {
        var r = _service.Create(_product, Json("""{ "sku": "TV-55-OLED", "name": "55\" OLED TV", "brand": "Lumina", "category": "Televisions", "price": "1299.00", "warrantyMonths": 24 }"""));
        Assert.True(r.IsValid);
        Assert.Equal(1L, r.Record!["id"]);
        Assert.Equal("55\" OLED TV", r.Record["name"]);
        Assert.Equal("1299.00", RecordJson.ToJson(_product, r.Record)["price"]);
        var list = _service.List(_product, new ListRequest());
        Assert.Equal("TV-55-OLED", Assert.Single(list.Items)["sku"]);
    }

    [Fact]
    public void Decimal_number_input_round_trips()
    {
        var r = _service.Create(_product, Json("""{"sku":"A","name":"n","brand":"b","category":"Audio","price":19.9,"warrantyMonths":1}"""));
        Assert.Equal("19.90", RecordJson.ToJson(_product, r.Record!)["price"]);
    }

    [Fact]
    public void Duplicate_sku_is_a_unique_error_and_inserts_nothing()
    {
        Assert.True(_service.Create(_product, Json(Body("TV-55-OLED"))).IsValid);
        var r = _service.Create(_product, Json(Body("TV-55-OLED", "Other")));
        Assert.False(r.IsValid);
        var e = Assert.Single(r.Errors);
        Assert.Equal(new FieldError("sku", "unique", "Sku is already used."), e);
        Assert.Equal(1, Count());
    }

    [Fact]
    public void Invalid_input_inserts_nothing()
    {
        var r = _service.Create(_product, Json("""{"name":"n","brand":"b","category":"Toys","price":"9.999","warrantyMonths":1,"colour":"red"}"""));
        Assert.False(r.IsValid);
        Assert.Equal(new List<string?> { "sku", "category", "price", "colour" }, r.Errors.Select(e => e.Field).ToList());
        Assert.Equal(0, Count());
    }
}
