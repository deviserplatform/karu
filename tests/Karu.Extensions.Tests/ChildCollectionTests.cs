using System.Text.Json;
using Karu.Extensions.Sdk;
using ContractKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions.Tests;

/// <summary>add-handler-child-collections in the SDK and the invoker: records carry an aggregate root's collections, and a
/// command handler replaces them with <see cref="HandlerResult.SetChildren"/>.</summary>
public sealed class ChildCollectionTests
{
    static readonly EntitySchema Line = new("Shop.OrderLine",
        [new FieldSchema("id", FieldKind.Id), new FieldSchema("product", FieldKind.Ref), new FieldSchema("quantity", FieldKind.Int),
         new FieldSchema("total", FieldKind.Decimal, IsComputed: true)]);

    static readonly EntitySchema Order = new("Shop.Order",
        [new FieldSchema("id", FieldKind.Id), new FieldSchema("number", FieldKind.String)],
        [new KeyValuePair<string, EntitySchema>("lines", Line)]);

    static Dictionary<string, object?> V(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

    static EntityRecord Sample() => EntityRecord.Create(Order, V(("id", 1L), ("number", "O-1"),
        ("lines", new[] { V(("id", 5L), ("product", new RecordRef(2, "Mug")), ("quantity", 3)) })));

    [Fact]
    public void A_record_carries_its_children_through_the_wire_format()
    {
        var record = Sample();
        var json = record.ToJson();
        Assert.Equal(JsonValueKind.Array, json.GetProperty("lines").ValueKind);
        var back = EntityRecord.FromJson(Order, json);
        var line = Assert.Single(back.Children("lines"));
        Assert.Equal((5L, "Mug", 3), (line.Id!.Value, line.Ref("product")!.Display, line.Get<int>("quantity")));
        Assert.Equal(json.GetRawText(), back.ToJson().GetRawText());
    }

    [Fact]
    public void Unknown_and_unloaded_collections_are_errors()
    {
        var bare = EntityRecord.Create(Order, V(("number", "O-1")));
        var unknown = Assert.Throws<UnknownFieldException>(() => bare.Children("lnes"));
        Assert.Equal("lines", unknown.Suggestion);
        Assert.False(bare.HasChildren("lines"));
        Assert.Throws<InvalidOperationException>(() => bare.Children("lines"));
        Assert.False(bare.ToJson().TryGetProperty("lines", out _));
        Assert.Throws<WireFormatException>(() => EntityRecord.FromJson(Order, JsonDocument.Parse("""{"lines":{}}""").RootElement));
        Assert.Throws<FieldTypeException>(() => EntityRecord.Create(Order, V(("lines", 3))));
    }

    [Fact]
    public void A_collection_cannot_share_a_field_name() =>
        Assert.Throws<ArgumentException>(() => new EntitySchema("Shop.Order", [new FieldSchema("lines", FieldKind.String)],
            [new KeyValuePair<string, EntitySchema>("lines", Line)]));

    [Fact]
    public void SetChildren_keeps_field_changes_and_replaces_a_repeated_collection()
    {
        var result = HandlerResult.Ok.Set("number", "O-2").SetChildren("lines", [V(("quantity", 1))]).SetChildren("lines", []).Set("number", "O-3");
        Assert.Equal("O-3", Assert.Single(result.Changes).Value);
        var (name, items) = Assert.Single(result.CollectionChanges);
        Assert.Equal("lines", name);
        Assert.Empty(items);
        Assert.Throws<InvalidOperationException>(() => HandlerResult.Fail(null, "no").SetChildren("lines", []));
    }

    static InvocationResult Invoke(Func<EntityRecord, HandlerResult> handle)
    {
        var schema = new ContractSchema("Shop.Rewrite", ContractKind.CommandHandler, Order, null,
            commands: new Dictionary<string, EntitySchema> { ["Shop.Rework"] = new("Shop.Rework", []) });
        var invoker = new InProcessInvoker([new BoundContract(schema, new Delegated(handle))]);
        var input = new HandlerInput("Shop.Rework", Sample(), EntityRecord.Create(new EntitySchema("Shop.Rework", []), V())).ToJson();
        return invoker.InvokeAsync("Shop.Rewrite", input).GetAwaiter().GetResult();
    }

    [Fact]
    public void The_handler_sees_the_children_and_its_collection_change_travels_in_changes()
    {
        var result = Invoke(record =>
        {
            var line = Assert.Single(record.Children("lines"));
            return HandlerResult.Ok.SetChildren("lines", [V(("id", line.Id), ("product", line.Ref("product")), ("quantity", 4)), V(("product", 9L), ("quantity", 1))]);
        });
        Assert.Null(result.Failure);
        var (name, json) = Assert.Single(result.Changes);
        Assert.Equal("lines", name);
        Assert.Equal("""[{"id":5,"product":2,"quantity":4},{"product":9,"quantity":1}]""", json.GetRawText());
        var items = ChildEffects.Read(Line, json);
        Assert.Equal(5L, items[0]["id"]);
        Assert.Equal(9L, items[1]["product"]);
        Assert.Equal(InvocationResult.FromJson(result.ToJson()).ToJson(), result.ToJson());
    }

    [Theory]
    [InlineData("unknown collection", "does not have")]
    [InlineData("field as collection", "is a field; use Set")]
    [InlineData("unknown child field", "item 0 sets 'qty'")]
    [InlineData("computed child field", "computed")]
    [InlineData("wrong type", "'quantity' is int")]
    [InlineData("bad id", "not the id of a record")]
    public void A_misfit_collection_change_is_a_failure(string what, string message)
    {
        var result = Invoke(_ => what switch
        {
            "unknown collection" => HandlerResult.Ok.SetChildren("items", []),
            "field as collection" => HandlerResult.Ok.SetChildren("number", []),
            "unknown child field" => HandlerResult.Ok.SetChildren("lines", [V(("qty", 1))]),
            "computed child field" => HandlerResult.Ok.SetChildren("lines", [V(("total", 1m))]),
            "wrong type" => HandlerResult.Ok.SetChildren("lines", [V(("quantity", "many"))]),
            _ => HandlerResult.Ok.SetChildren("lines", [V(("id", -1L))]),
        });
        Assert.Contains(message, result.Failure);
    }

    sealed class Delegated(Func<EntityRecord, HandlerResult> handle) : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) => handle(record);
    }
}
