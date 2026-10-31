using System.Text.Json;
using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.PostgreSql.Tests.Migrations;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>Port of the SQLite RecordServiceTests on a migrated PostgreSQL schema.</summary>
public class RecordServiceTests : IDisposable
{
    private readonly MigrationTestSupport.Workspace _ws = new();
    private readonly EntityDef _product = TestSupport.Product();
    private readonly RecordService _service;

    public RecordServiceTests()
    {
        _ws.AddProductMigration();
        Assert.True(new MigrationRunner(_ws.Provider).Migrate(_ws.PostgreSqlDir).Succeeded);
        _service = new RecordService(_ws.Provider, new AppModel("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [_product], [])], new DataSourceDef("default", "postgresql", null)));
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

    [PostgresFact]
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

    [PostgresFact]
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

    [PostgresFact]
    public void Price_is_a_string_with_scale_digits_in_json()
    {
        Seed25();
        var first = _service.List(_product, new ListRequest()).Items[0];
        var json = RecordJson.ToJson(_product, first);
        Assert.Equal("1299.00", json["price"]);
        Assert.Equal("""{"id":1,"sku":"SKU-01","name":"Item 01","brand":"Lumina","category":"Audio","price":"1299.00","warrantyMonths":12}""",
            JsonSerializer.Serialize(json));
    }

    [PostgresFact]
    public void Invalid_list_parameters_name_each_parameter()
    {
        var r = _service.List(_product, new ListRequest(Size: "500", Sort: "cost", Dir: "up"));
        Assert.False(r.IsValid);
        Assert.Equal(new List<string?> { "size", "sort", "dir" }, r.Errors.Select(e => e.Field).ToList());
    }

    [PostgresFact]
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

    [PostgresFact]
    public void Decimal_number_input_round_trips()
    {
        var r = _service.Create(_product, Json("""{"sku":"A","name":"n","brand":"b","category":"Audio","price":19.9,"warrantyMonths":1}"""));
        Assert.Equal("19.90", RecordJson.ToJson(_product, r.Record!)["price"]);
    }

    [PostgresFact]
    public void Duplicate_sku_is_a_unique_error_and_inserts_nothing()
    {
        Assert.True(_service.Create(_product, Json(Body("TV-55-OLED"))).IsValid);
        var r = _service.Create(_product, Json(Body("TV-55-OLED", "Other")));
        Assert.False(r.IsValid);
        var e = Assert.Single(r.Errors);
        Assert.Equal(new FieldError("sku", "unique", "Sku is already used."), e);
        Assert.Equal(1, Count());
    }

    [PostgresFact]
    public void Invalid_input_inserts_nothing()
    {
        var r = _service.Create(_product, Json("""{"name":"n","brand":"b","category":"Toys","price":"9.999","warrantyMonths":1,"colour":"red"}"""));
        Assert.False(r.IsValid);
        Assert.Equal(new List<string?> { "sku", "category", "price", "colour" }, r.Errors.Select(e => e.Field).ToList());
        Assert.Equal(0, Count());
    }
}

/// <summary>postgresql-dialect storage scenarios through the record service: decimal scale, 28 digits, UTC datetimes.</summary>
public class StorageRoundTripTests
{
    private static readonly EntityDef Measure = new("catalogue", "Measure",
    [
        TestSupport.Field("price", FieldType.Decimal, precision: 12, scale: 2),
        TestSupport.Field("amount", FieldType.Decimal, precision: 28, scale: 4),
        TestSupport.Field("takenAt", FieldType.DateTime),
        TestSupport.Field("day", FieldType.Date, required: false),
    ]);

    private static (RecordService Service, Karu.Data.Records.Record Created, Karu.Data.Records.Record Listed) CreateAndList(PgSchema schema, string json)
    {
        using (var c = schema.Open()) QueryAndWriteTests.CreateTables(schema.Provider, c, Measure);
        var service = new RecordService(schema.Provider, new AppModel("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [Measure], [])], new DataSourceDef("default", "postgresql", null)));
        var created = service.Create(Measure, JsonDocument.Parse(json).RootElement);
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        var listed = Assert.Single(service.List(Measure, new ListRequest()).Items);
        return (service, created.Record!, listed);
    }

    private const string Body =
        """{"price":"150","amount":"123456789012345678901234.5678","takenAt":"2026-10-28T09:05:00+01:00","day":"2026-10-28"}""";

    [PostgresFact]
    public void Decimal_keeps_its_scale()
    {
        using var schema = new PgSchema();
        var (_, created, listed) = CreateAndList(schema, Body);
        foreach (var r in new[] { created, listed })
        {
            Assert.Equal(150.00m, (decimal)r["price"]!);
            Assert.Equal("150.00", ((decimal)r["price"]!).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("150.00", RecordJson.ToJson(Measure, r)["price"]);
        }
        using var c = schema.Open();
        Assert.Equal("150.00", TestSupport.Scalar(c, "SELECT price::text FROM catalogue_measure"));
    }

    [PostgresFact]
    public void Large_decimal_beyond_sqlite_limit_round_trips_exactly()
    {
        using var schema = new PgSchema();
        var (_, created, listed) = CreateAndList(schema, Body);
        foreach (var r in new[] { created, listed })
        {
            Assert.Equal(123456789012345678901234.5678m, (decimal)r["amount"]!);
            Assert.Equal("123456789012345678901234.5678", RecordJson.ToJson(Measure, r)["amount"]);
        }
        using var c = schema.Open();
        Assert.Equal("123456789012345678901234.5678", TestSupport.Scalar(c, "SELECT amount::text FROM catalogue_measure"));
    }

    [PostgresFact]
    public void Datetime_is_stored_and_read_in_utc()
    {
        using var schema = new PgSchema();
        var (_, created, listed) = CreateAndList(schema, Body);
        var expected = new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc);
        foreach (var r in new[] { created, listed })
        {
            var at = Assert.IsType<DateTime>(r["takenAt"]);
            Assert.Equal(expected, at);
            Assert.Equal(DateTimeKind.Utc, at.Kind);
            Assert.Equal("2026-10-28T08:05:00.000Z", RecordJson.ToJson(Measure, r)["takenAt"]);
            Assert.Equal(new DateOnly(2026, 10, 28), r["day"]);
        }
        using var c = schema.Open();
        Assert.Equal(true, TestSupport.Scalar(c, "SELECT taken_at = '2026-10-28T08:05:00Z'::timestamptz FROM catalogue_measure"));
        Assert.Equal("timestamp with time zone", TestSupport.Scalar(c,
            "SELECT data_type FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'catalogue_measure' AND column_name = 'taken_at'"));
    }
}
