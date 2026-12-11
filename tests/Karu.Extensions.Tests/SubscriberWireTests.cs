using System.Text.Json;
using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class SubscriberWireTests
{
    [KaruContract("Catalogue.RecordPriceChange")]
    public sealed class RecordPriceChange : EventSubscriber
    {
        public override SubscriberResult Handle(EventRecord e) =>
            SubscriberResult.Ok.Create("PriceChange", new Dictionary<string, object?>
            {
                ["product"] = e.SourceId,
                ["price"] = e.Get<decimal>("price"),
                ["percent"] = e.Get<decimal>("percent"),
            });
    }

    static KeyValuePair<string, JsonElement> Value(string field, FieldKind kind, object? value)
    {
        Assert.True(WireFormat.TryEffectJson(kind, value, out var json));
        return new(field, json);
    }

    static EventRecord Repriced() => EventRecord.Create(ProductRepriced, "Catalogue.Product", 7,
        new Dictionary<string, object?> { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });

    [Fact]
    public void WritesKeepTheirOrder()
    {
        var values = new Dictionary<string, object?> { ["product"] = 7L, ["price"] = 110.00m };
        var result = SubscriberResult.Ok
            .Create("PriceChange", values)
            .Run("Catalogue.RepriceProduct", 7, new Dictionary<string, object?> { ["percent"] = 5m })
            .Create("Catalogue.PriceChange", new Dictionary<string, object?>())
            .Run("RepriceProduct", 8);
        values["percent"] = 1m; // the write took a copy
        Assert.True(result.Valid);
        Assert.Null(result.Refusal);
        Assert.Collection(result.Writes,
            w => { var c = Assert.IsType<CreateWrite>(w); Assert.Equal("PriceChange", c.Entity); Assert.Equal(["product", "price"], c.Values.Keys); },
            w => { var r = Assert.IsType<RunWrite>(w); Assert.Equal(("Catalogue.RepriceProduct", 7L), (r.Command, r.Id)); Assert.Equal(5m, r.Input["percent"]); },
            w => Assert.Equal("Catalogue.PriceChange", Assert.IsType<CreateWrite>(w).Entity),
            w => Assert.Empty(Assert.IsType<RunWrite>(w).Input));
        Assert.Empty(SubscriberResult.Ok.Writes);
    }

    [Fact]
    public void FailHasNoWrites()
    {
        var refused = SubscriberResult.Fail("Price changes are frozen.");
        Assert.False(refused.Valid);
        Assert.Equal("Price changes are frozen.", refused.Refusal);
        Assert.Empty(refused.Writes);
        Assert.Throws<InvalidOperationException>(() => refused.Create("PriceChange", new Dictionary<string, object?>()));
        Assert.Throws<InvalidOperationException>(() => refused.Run("RepriceProduct", 7));
        Assert.Throws<ArgumentException>(() => SubscriberResult.Fail(""));
        Assert.Throws<ArgumentException>(() => SubscriberResult.Ok.Create("", new Dictionary<string, object?>()));
        Assert.Throws<ArgumentNullException>(() => SubscriberResult.Ok.Create("PriceChange", null!));
    }

    [Fact]
    public void SubscriberImplementation()
    {
        IEventSubscriber subscriber = new RecordPriceChange();
        var create = Assert.IsType<CreateWrite>(Assert.Single(subscriber.Handle(Repriced()).Writes));
        Assert.Equal("PriceChange", create.Entity);
        Assert.Equal(7L, create.Values["product"]);
        Assert.Equal(110.00m, create.Values["price"]);
        Assert.Equal(10m, create.Values["percent"]);
    }

    [Fact]
    public void SubscriberOutcomeRoundTrip()
    {
        var result = InvocationResult.ForSubscriber("Catalogue.RecordPriceChange", null,
        [
            new WriteRequest.Create("Catalogue.PriceChange",
                [Value("product", FieldKind.Ref, 7L), Value("price", FieldKind.Decimal, 110.00m), Value("percent", FieldKind.Decimal, 10m)]),
            new WriteRequest.Run("Catalogue.RepriceProduct", 7, [Value("percent", FieldKind.Decimal, -2.5m)]),
        ]);
        var first = result.ToJson();
        Assert.Equal(
            """{"contract":"Catalogue.RecordPriceChange","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"Catalogue.PriceChange","values":{"product":7,"price":110.00,"percent":10}},{"run":"Catalogue.RepriceProduct","id":7,"input":{"percent":-2.5}}]}""",
            first);
        var back = InvocationResult.FromJson(first);
        Assert.Equal(first, back.ToJson());
        Assert.Equal(ContractKind.EventHandler, back.Kind);
        Assert.Collection(back.Writes,
            w =>
            {
                var c = Assert.IsType<WriteRequest.Create>(w);
                Assert.Equal("Catalogue.PriceChange", c.Entity);
                Assert.Equal(["product", "price", "percent"], c.Values.Select(v => v.Key));
                Assert.Equal("110.00", c.Values[1].Value.GetRawText());
                Assert.Equal(7L, WireFormat.ReadEffect(FieldKind.Ref, c.Values[0].Value));
            },
            w =>
            {
                var r = Assert.IsType<WriteRequest.Run>(w);
                Assert.Equal(("Catalogue.RepriceProduct", 7L), (r.Command, r.Id));
                Assert.Equal(-2.5m, WireFormat.ReadEffect(FieldKind.Decimal, Assert.Single(r.Input).Value));
            });
        Assert.Empty(back.Changes);
        Assert.Equal("""{"contract":"C.S","kind":"eventHandler","valid":true,"errors":[],"writes":[]}""",
            InvocationResult.ForSubscriber("C.S", null, []).ToJson());
    }

    [Fact]
    public void RefusedSubscriberOutcomeRoundTrip()
    {
        var result = InvocationResult.ForSubscriber("Catalogue.RecordPriceChange", "Price changes are frozen.", []);
        var first = result.ToJson();
        Assert.Equal(
            """{"contract":"Catalogue.RecordPriceChange","kind":"eventHandler","valid":false,"errors":[{"field":null,"message":"Price changes are frozen."}]}""",
            first);
        var back = InvocationResult.FromJson(first);
        Assert.Equal(first, back.ToJson());
        Assert.False(back.Valid);
        Assert.Equal("Price changes are frozen.", back.Refusal);
        var error = Assert.Single(back.Errors);
        Assert.Null(error.Field);
        Assert.Empty(back.Writes);
        Assert.Throws<ArgumentException>(() => InvocationResult.ForSubscriber("C.S", "No.", [new WriteRequest.Run("C.X", 1, [])]));
        Assert.Throws<ArgumentException>(() => InvocationResult.ForSubscriber("C.S", "", []));
    }

    [Fact]
    public void FromJsonRejectsMalformedSubscriberOutcomes()
    {
        foreach (var json in new[]
        {
            """{"contract":"C","kind":"eventHandler","valid":false,"errors":[{"field":null,"message":"m"}],"writes":[]}""",
            """{"contract":"C","kind":"eventHandler","valid":false,"errors":[{"field":"price","message":"m"}]}""",
            """{"contract":"C","kind":"eventHandler","valid":false,"errors":[{"field":null,"message":"m"},{"field":null,"message":"n"}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":{}}""",
            """{"contract":"C","kind":"rule","valid":true,"errors":[],"writes":[]}""",
            """{"contract":"C","kind":"commandHandler","valid":true,"errors":[],"changes":{},"writes":[]}""",
            """{"contract":"C","kind":"eventHandler","failure":"x","writes":[]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"PriceChange","values":{}}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"C.P","values":{},"extra":1}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"C.P"}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"C.P","values":{},"id":1}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"run":"C.X","id":1}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"run":"C.X","input":{}}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"run":"C.X","id":true,"input":{}}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"run":"C.X","id":"","input":{}}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"run":"C.X","id":1,"input":{},"values":{}}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"C.P","values":{"a":1,"a":2}}]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"writes":[[]]}""",
        })
            Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(json));
        Assert.Equal("an invocation result has writes on an invalid outcome",
            Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(
                """{"contract":"C","kind":"eventHandler","valid":false,"errors":[{"field":null,"message":"m"}],"writes":[]}""")).Message);
        Assert.Equal("an invocation result is a refused event handler outcome, which holds exactly one error with field null",
            Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(
                """{"contract":"C","kind":"eventHandler","valid":false,"errors":[{"field":"price","message":"m"}]}""")).Message);
    }

    [Fact]
    public void WriteRequestGuards()
    {
        Assert.Throws<ArgumentException>(() => new WriteRequest.Create("PriceChange", []));
        Assert.Throws<ArgumentException>(() => new WriteRequest.Create("Catalogue.", []));
        Assert.Throws<ArgumentException>(() => new WriteRequest.Create("A.B.C", []));
        Assert.Throws<ArgumentException>(() => new WriteRequest.Run("RepriceProduct", 7, []));
        Assert.Throws<ArgumentException>(() => new WriteRequest.Create("C.P", [Value("a", FieldKind.Int, 1), Value("a", FieldKind.Int, 2)]));
        Assert.Throws<ArgumentException>(() => new WriteRequest.Run("C.X", 1, [Value("", FieldKind.Int, 1)]));
        Assert.Equal("""{"run":"C.X","id":1,"input":{}}""", new WriteRequest.Run("C.X", 1, []).ToString());
        Assert.Equal("""{"create":"C.P","values":{"n":1}}""", WriteRequest.FromJson(Json("""{"values":{"n":1},"create":"C.P"}""")).ToString());
    }

    [Fact]
    public void SubscriberTargetsQualifyAndFind()
    {
        var t = CatalogueTargets;
        Assert.Equal(("catalogue", "Catalogue"), (t.Feature, t.Qualifier));
        Assert.Equal("Catalogue.PriceChange", t.Qualify("PriceChange"));
        Assert.Equal("Orders.Order", t.Qualify("Orders.Order"));
        Assert.True(t.IsOwn("Catalogue.PriceChange"));
        Assert.False(t.IsOwn("Orders.Order"));
        Assert.False(t.IsOwn("Catalogue."));
        Assert.False(t.IsOwn("CatalogueX.PriceChange"));
        Assert.Same(PriceChange, t.FindEntity("Catalogue.PriceChange"));
        Assert.Null(t.FindEntity("PriceChange"));
        Assert.Equal("Catalogue.Product", t.FindCommand("Catalogue.RepriceProduct")!.Entity);
        Assert.Equal("Catalogue.RepriceProduct", t.Commands[0].Command);
        Assert.Null(t.FindCommand("Catalogue.Product"));
        Assert.Equal(["Catalogue.Product", "Catalogue.PriceChange"], t.Entities.Select(e => e.QualifiedName));

        var order = new EntitySchema("Orders.Order", [new("id", FieldKind.Id)]);
        Assert.Throws<ArgumentException>(() => new SubscriberTargets("catalogue", "Catalogue", [order], []));
        Assert.Throws<ArgumentException>(() => new SubscriberTargets("catalogue", "Catalogue", [Product, Product], []));
        Assert.Throws<ArgumentException>(() => new SubscriberTargets("catalogue", "Catalogue", [PriceChange], [new CommandTarget("Catalogue.Product", RepriceInput)]));
        Assert.Throws<ArgumentException>(() => new SubscriberTargets("catalogue", "Catalogue", [Product],
            [new CommandTarget("Catalogue.Product", RepriceInput), new CommandTarget("Catalogue.Product", RepriceInput)]));
        Assert.Throws<ArgumentException>(() => new SubscriberTargets("orders", "Orders", [order],
            [new CommandTarget("Orders.Order", RepriceInput)]));
        Assert.Throws<ArgumentException>(() => new SubscriberTargets("", "Catalogue", [], []));
        Assert.Throws<ArgumentException>(() => new SubscriberTargets("catalogue", "Cata.logue", [], []));
        Assert.Throws<ArgumentException>(() => new CommandTarget("Catalogue.Product", Product));
        Assert.Throws<ArgumentException>(() => new CommandTarget("", RepriceInput));
    }

    [Fact]
    public void SubscriberInputWritersAndReaders()
    {
        var json = SubscriberInput.Write(Repriced());
        Assert.Equal(
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55","price":110.00,"percent":10}}""",
            json.GetRawText());
        Assert.Equal("Catalogue.ProductRepriced", SubscriberInput.ReadEvent(json));
        var back = SubscriberInput.Read(ProductRepriced, json);
        Assert.Equal(json.GetRawText(), SubscriberInput.Write(back).GetRawText());
    }
}
