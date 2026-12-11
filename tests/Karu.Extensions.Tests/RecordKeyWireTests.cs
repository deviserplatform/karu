using System.Text.Json;
using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class RecordKeyWireTests
{
    static EntityRecord Product7() => Record("""
        {"id":7,"sku":"TV-55","name":"Lumina","price":1299.00,"warrantyMonths":24,"active":true,"releasedOn":"2026-01-02","updatedAt":"2026-01-02T03:04:05.000Z","status":"active","brand":{"id":3,"display":"Lumina"},"premium":true}
        """);

    static string Handler() => new HandlerInput("Catalogue.RepriceProduct", Product7(),
        EntityRecord.Create(RepriceInput, new Dictionary<string, object?> { ["percent"] = 10m }), "req-1", 2, "Catalogue.X").ToString();

    static string Event() => EventRecord.Create(ProductRepriced, "Catalogue.Product", 7,
        new Dictionary<string, object?> { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m }).ToString();

    static string Subscriber()
    {
        Assert.True(WireFormat.TryEffectJson(FieldKind.Ref, 7L, out var product));
        Assert.True(WireFormat.TryEffectJson(FieldKind.Decimal, 110.00m, out var price));
        return InvocationResult.ForSubscriber("Catalogue.RecordPriceChange", null,
        [
            new WriteRequest.Create("Catalogue.PriceChange", [new("product", product), new("price", price)]),
            new WriteRequest.Run("Catalogue.RepriceProduct", 7, [new("percent", price)]),
        ]).ToJson();
    }

    static string Job() => new JobRow(7, ("sku", "TV-55"), ("price", 1299.00m), ("brand", 3L)).ToJson().GetRawText();

    [Fact]
    public void Integer_handler_input_is_byte_identical() => Assert.Equal(
        """
        {"command":"Catalogue.RepriceProduct","record":{"id":7,"sku":"TV-55","name":"Lumina","price":1299.00,"warrantyMonths":24,"active":true,"releasedOn":"2026-01-02","updatedAt":"2026-01-02T03:04:05.000Z","status":"active","brand":{"id":3,"display":"Lumina"},"premium":true},"input":{"percent":10},"requestId":"req-1","invocation":2,"subscriber":"Catalogue.X"}
        """, Handler());

    [Fact]
    public void Integer_event_is_byte_identical() => Assert.Equal(
        """
        {"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55","price":110.00,"percent":10}}
        """, Event());

    [Fact]
    public void Integer_subscriber_result_is_byte_identical() => Assert.Equal(
        """
        {"contract":"Catalogue.RecordPriceChange","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"Catalogue.PriceChange","values":{"product":7,"price":110.00}},{"run":"Catalogue.RepriceProduct","id":7,"input":{"percent":110.00}}]}
        """, Subscriber());

    [Fact]
    public void Integer_job_row_is_byte_identical() => Assert.Equal(
        """
        {"id":7,"values":[{"path":"sku","type":"string","value":"TV-55"},{"path":"price","type":"decimal","value":1299.00},{"path":"brand","type":"long","value":3}]}
        """, Job());
    // ---- keys that are not integers

    const string ShipperId = "0b6c1d52-3f0e-4a8e-9c3a-5a1f0c2d7e11";

    static readonly EntitySchema Territory = new("Logistics.Territory",
    [
        new("id", FieldKind.Id, Key: RecordKeyPartType.String),
        new("name", FieldKind.String),
        new("shipper", FieldKind.Ref, Key: RecordKeyPartType.Uuid),
        new("parent", FieldKind.Ref, Key: RecordKeyPartType.String),
        new("rank", FieldKind.Int),
    ]);

    static readonly EntitySchema Shipper = new("Logistics.Shipper",
    [
        new("id", FieldKind.Id, Key: RecordKeyPartType.Uuid),
        new("name", FieldKind.String),
    ]);

    static readonly EntitySchema TerritoryRenamed = new("Logistics.TerritoryRenamed", [new("name", FieldKind.String)]);

    const string TerritoryJson =
        $$"""{"id":"EU/WEST","name":"Europe West","shipper":{"id":"{{ShipperId}}","display":"Fast"},"parent":{"id":"EU","display":"Europe"},"rank":2}""";

    [Fact]
    public void String_keyed_record_and_uuid_reference_round_trip()
    {
        var record = EntityRecord.FromJson(Territory, Json(TerritoryJson));
        Assert.Equal(RecordKey.Of("EU/WEST"), record.Key);
        Assert.Equal(RecordKey.Of(Guid.Parse(ShipperId)), record.Ref("shipper")!.Key);
        Assert.Equal(RecordKey.Of("EU"), record.Ref("parent")!.Key);
        Assert.Equal(TerritoryJson, record.ToJson().GetRawText());

        var shipper = EntityRecord.FromJson(Shipper, Json($$"""{"id":"{{ShipperId}}","name":"Fast"}"""));
        Assert.Equal(RecordKey.Of(Guid.Parse(ShipperId)), shipper.Key);
        Assert.Equal($$"""{"id":"{{ShipperId}}","name":"Fast"}""", shipper.ToJson().GetRawText());
    }

    [Fact]
    public void Records_built_from_clr_values_write_their_keys_as_strings()
    {
        var record = EntityRecord.Create(Territory, new Dictionary<string, object?>
        {
            ["id"] = RecordKey.Of("EU/WEST"),
            ["name"] = "Europe West",
            ["shipper"] = new RecordRef(RecordKey.Of(Guid.Parse(ShipperId)), "Fast"),
            ["parent"] = new RecordRef(RecordKey.Of("EU"), "Europe"),
            ["rank"] = 2,
        });
        Assert.Equal(TerritoryJson, record.ToJson().GetRawText());
        var byClr = EntityRecord.Create(Territory, new Dictionary<string, object?> { ["id"] = "EU/WEST" });
        Assert.Equal(RecordKey.Of("EU/WEST"), byClr.Key);
        Assert.Equal(RecordKey.Of(Guid.Parse(ShipperId)),
            EntityRecord.Create(Shipper, new Dictionary<string, object?> { ["id"] = Guid.Parse(ShipperId) }).Key);
        Assert.Throws<FieldTypeException>(() => EntityRecord.Create(Territory, new Dictionary<string, object?> { ["id"] = 7L }));
        Assert.Throws<FieldTypeException>(() => EntityRecord.Create(Territory,
            new Dictionary<string, object?> { ["shipper"] = new RecordRef(7, "x") }));
    }

    [Theory]
    [InlineData("""{"id":7}""")]                                                       // a number for a string key
    [InlineData("""{"id":""}""")]                                                      // an empty string key
    [InlineData("""{"shipper":{"id":"0B6C1D52-3F0E-4A8E-9C3A-5A1F0C2D7E11","display":"x"}}""")] // an uppercase uuid
    [InlineData("""{"shipper":{"id":"EU","display":"x"}}""")]                          // a string that is no uuid
    [InlineData("""{"shipper":{"id":5,"display":"x"}}""")]                             // a number for a uuid reference
    public void Wrong_key_forms_are_wire_errors(string json) =>
        Assert.Throws<WireFormatException>(() => EntityRecord.FromJson(Territory, Json(json)));

    [Fact]
    public void An_integer_key_still_refuses_a_string()
    {
        Assert.Throws<WireFormatException>(() => Record("""{"id":"7"}"""));
        Assert.Throws<WireFormatException>(() => Record("""{"brand":{"id":"3","display":"x"}}"""));
    }

    [Fact]
    public void A_string_event_source_round_trips_and_a_uuid_source_reads_as_a_uuid()
    {
        var e = EventRecord.Create(TerritoryRenamed, "Logistics.Territory", RecordKey.Of("EU/WEST"),
            new Dictionary<string, object?> { ["name"] = "Europe West" });
        const string wire = """{"event":"Logistics.TerritoryRenamed","source":{"entity":"Logistics.Territory","id":"EU/WEST"},"fields":{"name":"Europe West"}}""";
        Assert.Equal(wire, e.ToString());
        var back = EventRecord.FromJson(TerritoryRenamed, Json(wire));
        Assert.Equal(RecordKey.Of("EU/WEST"), back.SourceKey);
        Assert.Equal(wire, back.ToString());
        Assert.Equal(wire, SubscriberInput.Write(back).GetRawText());

        var uuid = EventRecord.FromJson(TerritoryRenamed, Json(wire.Replace("EU/WEST", ShipperId)));
        Assert.Equal(RecordKey.Of(Guid.Parse(ShipperId)), uuid.SourceKey);
        Assert.Equal(wire.Replace("EU/WEST", ShipperId), uuid.ToString());
        Assert.Throws<WireFormatException>(() => EventRecord.FromJson(TerritoryRenamed, Json(wire.Replace("\"EU/WEST\"", "true"))));
    }

    [Fact]
    public void A_run_write_on_a_string_or_uuid_key_round_trips()
    {
        foreach (var (key, text) in new[] { (RecordKey.Of("EU/WEST"), "\"EU/WEST\""), (RecordKey.Of(Guid.Parse(ShipperId)), $"\"{ShipperId}\""), (RecordKey.Of(9), "9") })
        {
            var run = new WriteRequest.Run("C.X", key, []);
            var wire = """{"run":"C.X","id":ID,"input":{}}""".Replace("ID", text);
            Assert.Equal(wire, run.ToString());
            var back = Assert.IsType<WriteRequest.Run>(WriteRequest.FromJson(Json(wire)));
            Assert.Equal(key, back.Key);
            Assert.Equal(wire, back.ToString());
        }
        Assert.Equal("""{"run":"C.X","id":1,"input":{}}""", new WriteRequest.Run("C.X", 1, []).ToString());
    }

    [Fact]
    public async Task A_subscriber_runs_a_command_on_a_string_key()
    {
        var territories = new EntitySchema("Logistics.Territory", [new("id", FieldKind.Id, Key: RecordKeyPartType.String), new("name", FieldKind.String)]);
        var rename = new EntitySchema("Logistics.RenameTerritory", [new("name", FieldKind.String)]);
        var targets = new SubscriberTargets("logistics", "Logistics", [territories], [new CommandTarget("Logistics.Territory", rename)]);
        var schema = new ContractSchema("Logistics.OnRenamed", ContractKind.EventHandler, TerritoryRenamed, null, targets: targets);
        var invoker = new Karu.Extensions.InProcessInvoker([new Karu.Extensions.BoundContract(schema, new RunsOnTheSource())]);
        var input = SubscriberInput.Write(EventRecord.Create(TerritoryRenamed, "Logistics.Territory", RecordKey.Of("EU/WEST"),
            new Dictionary<string, object?> { ["name"] = "Europe West" }));
        var result = await invoker.InvokeAsync("Logistics.OnRenamed", input);
        Assert.Null(result.Failure);
        Assert.Equal(
            """{"contract":"Logistics.OnRenamed","kind":"eventHandler","valid":true,"errors":[],"writes":[{"run":"Logistics.RenameTerritory","id":"EU/WEST","input":{"name":"Europe West"}}]}""",
            result.ToJson());
    }

    public sealed class RunsOnTheSource : EventSubscriber
    {
        public override SubscriberResult Handle(EventRecord e) =>
            SubscriberResult.Ok.Run("RenameTerritory", e.SourceKey, new Dictionary<string, object?> { ["name"] = e.Get<string>("name") });
    }

    [Fact]
    public void A_job_row_with_a_string_or_uuid_key_round_trips()
    {
        var row = new JobRow(RecordKey.Of("EU/WEST"), ("name", "Europe West"));
        const string wire = """{"id":"EU/WEST","values":[{"path":"name","type":"string","value":"Europe West"}]}""";
        Assert.Equal(wire, row.ToJson().GetRawText());
        var back = JobRow.FromJson(Json(wire));
        Assert.Equal(RecordKey.Of("EU/WEST"), back.Key);
        Assert.Equal(wire, back.ToJson().GetRawText());
        Assert.Equal(RecordKey.Of(Guid.Parse(ShipperId)), JobRow.FromJson(Json(wire.Replace("EU/WEST", ShipperId))).Key);
        Assert.Throws<WireFormatException>(() => JobRow.FromJson(Json(wire.Replace("\"EU/WEST\"", "true"))));
    }

    [Fact]
    public void Effects_on_a_uuid_or_string_reference_are_keys()
    {
        var shipper = Territory.Find("shipper")!;
        var key = RecordKey.Of(Guid.Parse(ShipperId));
        foreach (var value in new object[] { key, new RecordRef(key, "Fast"), Guid.Parse(ShipperId) })
        {
            Assert.True(WireFormat.TryEffectJson(shipper, value, out var json));
            Assert.Equal($"\"{ShipperId}\"", json.GetRawText());
            Assert.Equal(key, WireFormat.ReadEffect(shipper, json));
        }
        Assert.False(WireFormat.TryEffectJson(shipper, 7L, out _));
        Assert.False(WireFormat.TryEffectJson(shipper, RecordKey.Of("EU"), out _));
        Assert.True(WireFormat.TryEffectJson(shipper, null, out var none));
        Assert.Equal("null", none.GetRawText());
        // An integer reference keeps its number, for a long, a key and a reference alike.
        var brand = Product.Find("brand")!;
        foreach (var value in new object[] { 3L, RecordKey.Of(3), new RecordRef(3, "x") })
        {
            Assert.True(WireFormat.TryEffectJson(brand, value, out var json));
            Assert.Equal("3", json.GetRawText());
        }
    }

    [Fact]
    public void The_schema_marks_non_integer_keys_with_key_only()
    {
        // Integer keys: no "key" anywhere, so the bytes are what they were before the change.
        Assert.DoesNotContain("\"key\"", Product.ToJson());
        Assert.Equal(
            """{"entity":"Catalogue.PriceChange","fields":[{"name":"id","type":"id"},{"name":"product","type":"ref"},{"name":"price","type":"decimal"},{"name":"percent","type":"decimal"}]}""",
            PriceChange.ToJson());
        Assert.Equal(
            """{"entity":"Logistics.Territory","fields":[{"name":"id","type":"id","key":"string"},{"name":"name","type":"string"},{"name":"shipper","type":"ref","key":"uuid"},{"name":"parent","type":"ref","key":"string"},{"name":"rank","type":"int"}]}""",
            Territory.ToJson());
        Assert.Equal("""{"entity":"Logistics.Shipper","fields":[{"name":"id","type":"id","key":"uuid"},{"name":"name","type":"string"}]}""", Shipper.ToJson());
        Assert.Equal(RecordKeyPartType.Integer, Product.IdField!.Key);
        Assert.Throws<ArgumentException>(() => new FieldSchema("name", FieldKind.String, Key: RecordKeyPartType.Uuid));
    }
    [Fact]
    public void SchemaMap_carries_the_key_type_of_ids_and_references()
    {
        var shipperId = Karu.Metamodel.FieldDef.ForDeclaredId(Karu.Metamodel.KeyType.Uuid, false, null);
        var shipper = new Karu.Metamodel.EntityDef("logistics", "Shipper", [],
            key: new Karu.Metamodel.KeyDef([shipperId], Karu.Metamodel.KeySource.Declared, Karu.Metamodel.KeyType.Uuid, false,
                Karu.Metamodel.KeyGeneration.Default, null));
        var codeId = Karu.Metamodel.FieldDef.ForDeclaredId(Karu.Metamodel.KeyType.String, true, 20);
        var territory = new Karu.Metamodel.EntityDef("logistics", "Territory",
        [
            new Karu.Metamodel.FieldDef("shipper", Karu.Metamodel.FieldType.Ref, "shipper_id", Karu.Metamodel.Label.ForField("logistics", "Territory", "shipper"),
                target: new Karu.Metamodel.ReferenceTarget("Logistics.Shipper", "logistics_shipper", KeyType: Karu.Metamodel.KeyType.Uuid)),
            new Karu.Metamodel.FieldDef("brand", Karu.Metamodel.FieldType.Ref, "brand_id", Karu.Metamodel.Label.ForField("logistics", "Territory", "brand"),
                target: new Karu.Metamodel.ReferenceTarget("Logistics.Brand", "logistics_brand")),
        ], key: new Karu.Metamodel.KeyDef([codeId], Karu.Metamodel.KeySource.Declared, Karu.Metamodel.KeyType.String, true,
            Karu.Metamodel.KeyGeneration.None, 20));

        var shipperSchema = Karu.Extensions.SchemaMap.Entity(shipper);
        Assert.Equal(RecordKeyPartType.Uuid, shipperSchema.IdField!.Key);
        Assert.Equal("""{"entity":"Logistics.Shipper","fields":[{"name":"id","type":"id","key":"uuid"}]}""", shipperSchema.ToJson());

        var territorySchema = Karu.Extensions.SchemaMap.Entity(territory);
        Assert.Equal(RecordKeyPartType.String, territorySchema.IdField!.Key);
        Assert.Equal(RecordKeyPartType.Uuid, territorySchema.Find("shipper")!.Key);
        Assert.Equal(RecordKeyPartType.Integer, territorySchema.Find("brand")!.Key);
        Assert.Equal(
            """{"entity":"Logistics.Territory","fields":[{"name":"id","type":"id","key":"string"},{"name":"shipper","type":"ref","key":"uuid"},{"name":"brand","type":"ref"}]}""",
            territorySchema.ToJson());
    }
}
