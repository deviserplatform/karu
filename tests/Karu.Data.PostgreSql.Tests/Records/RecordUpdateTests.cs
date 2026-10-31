using System.Text.Json;
using Karu.Data.Migrations;
using Karu.Data.Records;
using Karu.Data.PostgreSql.Tests.Migrations;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>Port of the SQLite RecordUpdateTests: RecordService.Get and Update over TestSupport.Catalogue (design D6, data-api scenarios on read and update).</summary>
public class RecordUpdateTests : IDisposable
{
    private readonly MigrationTestSupport.Workspace _ws = new();
    private readonly AppModel _model = TestSupport.Catalogue();
    private readonly RecordService _service;

    public RecordUpdateTests()
    {
        var snapshot = ModelSnapshot.From(_model.Entities);
        var plan = ScriptWriter.Plan(_ws.Provider, _ws.PostgreSqlDir, ModelSnapshot.Empty, snapshot);
        ScriptWriter.Write(_ws.PostgreSqlDir, plan.Script!);
        Assert.True(new MigrationRunner(_ws.Provider).Migrate(_ws.PostgreSqlDir).Succeeded);
        _service = new RecordService(_ws.Provider, _model);
    }

    public void Dispose() => _ws.Dispose();

    private EntityDef E(string name) => _model.FindEntity("Catalogue." + name)!;
    private EntityDef ProductEntity => E("Product");

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;

    private long Create(string entity, string json)
    {
        var r = _service.Create(E(entity), Json(json));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private long Brand(string name) => Create("Brand", $$"""{"name":"{{name}}"}""");

    private static string Body(string sku, long brand, string price = "1299.00", string name = "OLED TV") =>
        $$"""{"sku":"{{sku}}","name":"{{name}}","brand":{{brand}},"category":null,"price":"{{price}}","status":"Active"}""";

    private long Product(string sku, long brand, string price = "1299.00") => Create("Product", Body(sku, brand, price));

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

    private string Read(long id) => JsonSerializer.Serialize(RecordJson.ToJson(ProductEntity, _service.Get(ProductEntity, id)!));

    [PostgresFact]
    public void Get_returns_the_live_record_in_list_item_shape()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        Assert.Equal(
            $$"""{"id":{{id}},"sku":"TV-55-OLED","name":"OLED TV","brand":{"id":{{lumina}},"display":"Lumina"},"category":null,"price":"1299.00","status":"Active"}""",
            Read(id));
    }

    [PostgresFact]
    public void Get_returns_null_for_a_missing_id()
    {
        Product("TV-55-OLED", Brand("Lumina"));
        Assert.Null(_service.Get(ProductEntity, 999));
    }

    [PostgresFact]
    public void Get_returns_null_for_a_soft_deleted_record()
    {
        var id = Product("TV-55-OLED", Brand("Lumina"));
        SoftDelete("catalogue_product", id);
        Assert.Null(_service.Get(ProductEntity, id));
    }

    [PostgresFact]
    public void Change_a_price()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        var r = _service.Update(ProductEntity, id, Json(Body("TV-55-OLED", lumina, "1199.00")));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.False(r.NotFound);
        Assert.Equal(id, r.Record!["id"]);
        Assert.Equal(1199.00m, r.Record["price"]);
        Assert.Equal("1199.00", RecordJson.ToJson(ProductEntity, r.Record)["price"]);
        Assert.Contains("\"price\":\"1199.00\"", Read(id));
    }

    [PostgresFact]
    public void A_field_left_out_becomes_null()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        var r = _service.Update(ProductEntity, id, Json($$"""{"sku":"TV-55-OLED","name":"OLED TV","brand":{{lumina}}}"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Null(r.Record!["price"]);
        Assert.Null(r.Record["status"]);
        Assert.Null(_service.Get(ProductEntity, id)!["price"]);
    }

    [PostgresFact]
    public void Required_field_left_out_leaves_the_record_unchanged()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        var before = Read(id);
        var r = _service.Update(ProductEntity, id, Json($$"""{"sku":"TV-55-OLED","brand":{{lumina}},"price":"1.00"}"""));
        Assert.False(r.IsValid);
        Assert.False(r.NotFound);
        Assert.Null(r.Record);
        var error = Assert.Single(r.Errors);
        Assert.Equal(("name", "required"), (error.Field, error.Code));
        Assert.Equal(before, Read(id));
    }

    [PostgresFact]
    public void Update_of_a_missing_record_is_not_found_and_inserts_nothing()
    {
        var lumina = Brand("Lumina");
        Product("TV-55-OLED", lumina);
        var r = _service.Update(ProductEntity, 999, Json(Body("NEW-1", lumina)));
        Assert.True(r.NotFound);
        Assert.False(r.IsValid);
        Assert.Null(r.Record);
        Assert.Empty(r.Errors);
        Assert.Equal(1, Count("catalogue_product"));
        Assert.Null(_service.Get(ProductEntity, 999));
    }

    [PostgresFact]
    public void Keep_its_own_unique_value()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        var r = _service.Update(ProductEntity, id, Json(Body("TV-55-OLED", lumina, name: "Renamed")));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal("Renamed", r.Record!["name"]);
    }

    [PostgresFact]
    public void Take_another_records_unique_value()
    {
        var lumina = Brand("Lumina");
        Product("TV-55-OLED", lumina);
        var eight = Product("TV-65-OLED", lumina);
        var before = Read(eight);
        var r = _service.Update(ProductEntity, eight, Json(Body("TV-55-OLED", lumina)));
        Assert.False(r.NotFound);
        Assert.Equal(new FieldError("sku", "unique", "Sku is already used."), Assert.Single(r.Errors));
        Assert.Equal(before, Read(eight));
    }

    [PostgresFact]
    public void Unique_value_of_a_deleted_record_can_be_taken()
    {
        var lumina = Brand("Lumina");
        var old = Product("TV-55-OLED", lumina);
        var other = Product("TV-65-OLED", lumina);
        SoftDelete("catalogue_product", old);
        Assert.True(_service.Update(ProductEntity, other, Json(Body("TV-55-OLED", lumina))).IsValid);
    }

    [PostgresFact]
    public void Id_in_the_body_is_an_error_on_id_and_changes_neither_product()
    {
        var lumina = Brand("Lumina");
        var seven = Product("TV-55-OLED", lumina);
        var eight = Product("TV-65-OLED", lumina);
        var (before7, before8) = (Read(seven), Read(eight));
        var body = $$"""{"id":{{eight}},"sku":"TV-55-OLED","name":"Changed","brand":{{lumina}},"price":"1.00"}""";
        var r = _service.Update(ProductEntity, seven, Json(body));
        Assert.False(r.NotFound);
        var error = Assert.Single(r.Errors);
        Assert.Equal(("id", "readOnly"), (error.Field, error.Code));
        Assert.Equal(before7, Read(seven));
        Assert.Equal(before8, Read(eight));
    }

    [PostgresFact]
    public void DeletedAt_and_unknown_fields_in_the_body_are_errors()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        var body = $$"""{"deletedAt":"2026-10-29T10:00:00Z","sku":"TV-55-OLED","name":"X","brand":{{lumina}},"colour":"red"}""";
        var r = _service.Update(ProductEntity, id, Json(body));
        Assert.Equal([("deletedAt", "readOnly"), ("colour", "unknownField")], r.Errors.Select(e => (e.Field, e.Code)).ToList());
        Assert.NotNull(_service.Get(ProductEntity, id));
    }

    [PostgresFact]
    public void Reference_to_a_deleted_brand_is_a_reference_error()
    {
        var lumina = Brand("Lumina");
        var gone = Brand("Lumen");
        var id = Product("TV-55-OLED", lumina);
        SoftDelete("catalogue_brand", gone);
        var before = Read(id);
        var r = _service.Update(ProductEntity, id, Json(Body("TV-55-OLED", gone)));
        Assert.Equal(new FieldError("brand", "reference", $"Brand {gone} does not exist."), Assert.Single(r.Errors));
        Assert.Equal(before, Read(id));
    }

    [PostgresFact]
    public void Errors_are_in_field_order()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        var r = _service.Update(ProductEntity, id, Json("""{"name":"X","brand":999,"price":"9.999","status":"Toys"}"""));
        Assert.Equal(["sku", "brand", "price", "status"], r.Errors.Select(e => e.Field).ToList());
        Assert.Equal("reference", r.Errors[1].Code);
    }

    [PostgresFact]
    public void Update_of_a_soft_deleted_record_is_not_found_and_writes_nothing()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        SoftDelete("catalogue_product", id);
        var r = _service.Update(ProductEntity, id, Json(Body("TV-55-OLED", lumina, "1.00")));
        Assert.True(r.NotFound);
        using var c = _ws.Provider.Connections.Open();
        Assert.Equal("OLED TV", TestSupport.Scalar(c, $"SELECT \"name\" FROM \"catalogue_product\" WHERE \"id\" = {id}"));
        Assert.Equal(1L, Convert.ToInt64(TestSupport.Scalar(c,
            $"SELECT COUNT(*) FROM \"catalogue_product\" WHERE \"id\" = {id} AND \"price\" = 1299")));
    }

    [PostgresFact]
    public void Not_found_wins_over_field_errors()
    {
        var r = _service.Update(ProductEntity, 999, Json("""{"id":1}"""));
        Assert.True(r.NotFound);
        Assert.Empty(r.Errors);
    }
}
