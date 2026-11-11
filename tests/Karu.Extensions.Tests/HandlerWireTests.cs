using System.Text.Json;
using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class HandlerWireTests
{
    [KaruContract("Catalogue.ApplyPriceChange")]
    public sealed class ApplyPriceChange : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input)
        {
            var price = record.Get<decimal>("price");
            var percent = input.Get<decimal>("percent");
            return HandlerResult.Ok.Set("price", Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero));
        }
    }

    static JsonElement Effect(FieldKind kind, object? value)
    {
        Assert.True(WireFormat.TryEffectJson(kind, value, out var json));
        return json;
    }

    static KeyValuePair<string, JsonElement> Change(string field, FieldKind kind, object? value) => new(field, Effect(kind, value));

    [Fact]
    public void SetKeepsInsertionOrderAndTheLastSetWins()
    {
        var first = HandlerResult.Ok.Set("price", 1m);
        var result = first.Set("name", "TV").Set("price", 2m).Set("active", true);
        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
        Assert.Equal(["price", "name", "active"], result.Changes.Select(c => c.Key));
        Assert.Equal(2m, result.Changes[0].Value);
        // Immutable: earlier results are untouched.
        Assert.Equal(1m, Assert.Single(first.Changes).Value);
        Assert.Empty(HandlerResult.Ok.Changes);
        Assert.Throws<ArgumentException>(() => HandlerResult.Ok.Set("", 1));
    }

    [Fact]
    public void FailHasNoChanges()
    {
        var one = HandlerResult.Fail("price", "Too low.");
        Assert.False(one.Valid);
        Assert.Empty(one.Changes);
        Assert.Equal(("price", "Too low."), (one.Errors[0].Field, one.Errors[0].Message));
        var two = HandlerResult.Fail(new RuleError(null, "No."), new RuleError("name", "Bad name."));
        Assert.Equal([null, "name"], two.Errors.Select(e => e.Field));
        Assert.Empty(two.Changes);
        Assert.Throws<InvalidOperationException>(() => one.Set("price", 1m));
        Assert.Throws<ArgumentException>(() => HandlerResult.Fail());
        Assert.Throws<ArgumentException>(() => HandlerResult.Fail("price", ""));
    }

    [Fact]
    public void CommandHandlerImplementation()
    {
        var record = EntityRecord.Create(Product, new Dictionary<string, object?> { ["id"] = 7L, ["price"] = 100.00m });
        var input = EntityRecord.Create(RepriceInput, new Dictionary<string, object?> { ["percent"] = 10m });
        ICommandHandler handler = new ApplyPriceChange();
        var result = handler.Handle(record, input);
        var change = Assert.Single(result.Changes);
        Assert.Equal("price", change.Key);
        Assert.Equal(110.00m, change.Value);
        Assert.Equal("110.00", ((decimal)change.Value!).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void HandlerOutcomeRoundTrip()
    {
        var result = InvocationResult.ForHandler("Catalogue.ApplyPriceChange", [], [Change("price", FieldKind.Decimal, 1137.49m)]);
        var first = result.ToJson();
        Assert.Equal("""{"contract":"Catalogue.ApplyPriceChange","kind":"commandHandler","valid":true,"errors":[],"changes":{"price":1137.49}}""", first);
        var back = InvocationResult.FromJson(first);
        Assert.Equal(first, back.ToJson());
        Assert.Equal(ContractKind.CommandHandler, back.Kind);
        Assert.True(back.Valid);
        var change = Assert.Single(back.Changes);
        Assert.Equal("price", change.Key);
        Assert.Equal(JsonValueKind.Number, change.Value.ValueKind);
        Assert.Equal("1137.49", change.Value.GetRawText());
        Assert.Equal(1137.49m, WireFormat.ReadEffect(FieldKind.Decimal, change.Value));
        Assert.Empty(back.Writes);
        Assert.Null(back.Refusal);
    }

    [Fact]
    public void EmptyAndInvalidHandlerOutcomesRoundTrip()
    {
        foreach (var result in new[]
        {
            InvocationResult.ForHandler("Catalogue.ApplyPriceChange", [], []),
            InvocationResult.ForHandler("Catalogue.ApplyPriceChange", [new RuleError(null, "No."), new RuleError("price", "Too low.")], []),
            InvocationResult.ForFailure("Catalogue.ApplyPriceChange", ContractKind.CommandHandler, "Contract 'Catalogue.ApplyPriceChange' failed: boom"),
        })
        {
            var first = result.ToJson();
            Assert.Equal(first, InvocationResult.FromJson(first).ToJson());
        }
        Assert.Equal("""{"contract":"H.X","kind":"commandHandler","valid":true,"errors":[],"changes":{}}""",
            InvocationResult.ForHandler("H.X", [], []).ToJson());
        Assert.Equal("""{"contract":"H.X","kind":"commandHandler","valid":false,"errors":[{"field":"price","message":"Too low."}]}""",
            InvocationResult.ForHandler("H.X", [new RuleError("price", "Too low.")], []).ToJson());
        Assert.Empty(InvocationResult.ForHandler("H.X", [new RuleError("price", "Too low.")], []).Changes);
    }

    [Fact]
    public void ExistingRuleRoundTripIsUnchanged()
    {
        var first = InvocationResult.ForOutcome("Catalogue.PremiumNeedsWarranty", [new RuleError("warrantyMonths", "Premium products need at least 12 warranty months.")]).ToJson();
        Assert.Equal(
            """{"contract":"Catalogue.PremiumNeedsWarranty","kind":"rule","valid":false,"errors":[{"field":"warrantyMonths","message":"Premium products need at least 12 warranty months."}]}""",
            first);
        Assert.Equal(first, InvocationResult.FromJson(first).ToJson());
        Assert.Equal("""{"contract":"C.R","kind":"rule","valid":true,"errors":[]}""", InvocationResult.ForOutcome("C.R", []).ToJson());
        Assert.Empty(InvocationResult.FromJson(first).Changes);
    }

    [Fact]
    public void FromJsonRejectsMisplacedChanges()
    {
        foreach (var json in new[]
        {
            """{"contract":"C","kind":"rule","valid":true,"errors":[],"changes":{}}""",
            """{"contract":"C","kind":"rule","valid":false,"errors":[{"field":null,"message":"m"}],"changes":{}}""",
            """{"contract":"C","kind":"commandHandler","valid":false,"errors":[{"field":null,"message":"m"}],"changes":{}}""",
            """{"contract":"C","kind":"commandHandler","valid":false,"errors":[{"field":null,"message":"m"}],"changes":{"price":1}}""",
            """{"contract":"C","kind":"commandHandler","valid":true,"errors":[]}""",
            """{"contract":"C","kind":"commandHandler","valid":true,"errors":[],"changes":[]}""",
            """{"contract":"C","kind":"commandHandler","valid":true,"errors":[],"changes":{"price":1,"price":2}}""",
            """{"contract":"C","kind":"commandHandler","valid":true,"errors":[],"changes":{},"writes":[]}""",
            """{"contract":"C","kind":"eventHandler","valid":true,"errors":[],"changes":{},"writes":[]}""",
            """{"contract":"C","kind":"calculation","value":1,"changes":{}}""",
            """{"contract":"C","kind":"commandHandler","failure":"x","changes":{}}""",
            """{"contract":"C","kind":"commandHandler","value":1}""",
            """{"contract":"C","kind":"calculation","valid":true,"errors":[]}""",
            """{"contract":"C","valid":true,"errors":[],"changes":{}}""",
            """{"contract":"C","kind":"CommandHandler","valid":true,"errors":[],"changes":{}}""",
        })
            Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(json));
        Assert.Equal("an invocation result has changes on a rule outcome; only a command handler returns changes",
            Assert.Throws<WireFormatException>(() => InvocationResult.FromJson("""{"contract":"C","kind":"rule","valid":true,"errors":[],"changes":{}}""")).Message);
        Assert.Equal("an invocation result has kind 'handler'; kind is calculation, rule, commandHandler, eventHandler, approverResolver or rowFilter",
            Assert.Throws<WireFormatException>(() => InvocationResult.FromJson("""{"contract":"C","kind":"handler","failure":"x"}""")).Message);
    }

    [Fact]
    public void ForHandlerGuards()
    {
        Assert.Throws<ArgumentException>(() =>
            InvocationResult.ForHandler("H.X", [new RuleError(null, "No.")], [Change("price", FieldKind.Decimal, 1m)]));
        Assert.Throws<ArgumentException>(() =>
            InvocationResult.ForHandler("H.X", [], [Change("price", FieldKind.Decimal, 1m), Change("price", FieldKind.Decimal, 2m)]));
        Assert.Throws<ArgumentException>(() => InvocationResult.ForHandler("H.X", [], [Change("", FieldKind.Decimal, 1m)]));
        Assert.Throws<ArgumentException>(() => InvocationResult.ForHandler("", [], []));
    }

    [Fact]
    public void AReferenceChangeIsAJsonInteger()
    {
        Assert.Equal("3", Effect(FieldKind.Ref, new RecordRef(3, "Lumina")).GetRawText());
        Assert.Equal("3", Effect(FieldKind.Ref, 3L).GetRawText());
        Assert.Equal("3", Effect(FieldKind.Ref, 3).GetRawText());
        Assert.Equal(JsonValueKind.Null, Effect(FieldKind.Ref, null).ValueKind);
        Assert.False(WireFormat.TryEffectJson(FieldKind.Ref, "3", out _));
        Assert.False(WireFormat.TryEffectJson(FieldKind.Decimal, "1.5", out _));
        Assert.Equal("\"Active\"", Effect(FieldKind.Enum, "Active").GetRawText());
        Assert.Equal(3L, WireFormat.ReadEffect(FieldKind.Ref, Json("3")));
        Assert.Throws<WireFormatException>(() => WireFormat.ReadEffect(FieldKind.Ref, Json("""{"id":3,"display":"Lumina"}""")));

        var json = InvocationResult.ForHandler("Catalogue.ApplyPriceChange", [], [Change("brand", FieldKind.Ref, new RecordRef(3, "Lumina"))]).ToJson();
        Assert.Equal("""{"contract":"Catalogue.ApplyPriceChange","kind":"commandHandler","valid":true,"errors":[],"changes":{"brand":3}}""", json);
        Assert.Equal(json, InvocationResult.FromJson(json).ToJson());
    }

    [Fact]
    public void HandlerInputRoundTrip()
    {
        var record = EntityRecord.Create(Product, new Dictionary<string, object?>
        {
            ["id"] = 7L, ["sku"] = "TV-55", ["price"] = 100.00m, ["brand"] = new RecordRef(3, "Lumina"), ["premium"] = false,
        });
        var input = EntityRecord.Create(RepriceInput, new Dictionary<string, object?> { ["percent"] = 10m });
        var text = new HandlerInput("Catalogue.RepriceProduct", record, input).ToString();
        Assert.Equal(
            """{"command":"Catalogue.RepriceProduct","record":{"id":7,"sku":"TV-55","name":null,"price":100.00,"warrantyMonths":null,"active":null,"releasedOn":null,"updatedAt":null,"status":null,"brand":{"id":3,"display":"Lumina"},"premium":false},"input":{"percent":10}}""",
            text);
        var json = Json(text);
        Assert.Equal("Catalogue.RepriceProduct", HandlerInput.ReadCommand(json));
        var back = HandlerInput.FromJson(json, Product, RepriceInput);
        Assert.Equal(text, back.ToString());
        Assert.Equal(text, back.ToJson().GetRawText());
        Assert.False(back.Record.ForCalculation);
        Assert.False(back.Record.Get<bool>("premium")); // computed fields are readable
        Assert.Equal(10m, back.Input.Get<decimal>("percent"));
        Assert.Equal("Catalogue.RepriceProduct", back.Input.Entity);
        Assert.Equal("Entity 'Catalogue.RepriceProduct' has no field 'percnt'. Did you mean 'percent'? Known fields: percent.",
            Assert.Throws<UnknownFieldException>(() => back.Input.Get<decimal>("percnt")).Message);
    }

    [Fact]
    public void HandlerInputIsReadStrictly()
    {
        var other = new EntitySchema("Catalogue.AdjustPrice", [new("percent", FieldKind.Decimal)]);
        Assert.Equal("a handler input is for command 'Catalogue.RepriceProduct', not 'Catalogue.AdjustPrice'",
            Assert.Throws<WireFormatException>(() =>
                HandlerInput.FromJson(Json("""{"command":"Catalogue.RepriceProduct","record":{},"input":{}}"""), Product, other)).Message);
        foreach (var bad in new[]
        {
            """[]""",
            """{"record":{},"input":{}}""",
            """{"command":"Catalogue.RepriceProduct","input":{}}""",
            """{"command":"Catalogue.RepriceProduct","record":{}}""",
            """{"command":"Catalogue.RepriceProduct","record":{},"input":{},"extra":1}""",
            """{"command":1,"record":{},"input":{}}""",
            """{"command":"Catalogue.RepriceProduct","record":[],"input":{}}""",
        })
            Assert.Throws<WireFormatException>(() => HandlerInput.ReadCommand(Json(bad)));
        Assert.Throws<UnknownFieldException>(() =>
            HandlerInput.FromJson(Json("""{"command":"Catalogue.RepriceProduct","record":{},"input":{"percnt":1}}"""), Product, RepriceInput));
    }

    [Fact]
    public void HandlerInputGuards()
    {
        var record = EntityRecord.Create(Product, new Dictionary<string, object?>());
        var input = EntityRecord.Create(RepriceInput, new Dictionary<string, object?>());
        Assert.Throws<ArgumentException>(() => new HandlerInput("Catalogue.Other", record, input));
        Assert.Throws<ArgumentException>(() => new HandlerInput("", record, input));
        Assert.Throws<ArgumentException>(() => new HandlerInput("Catalogue.RepriceProduct", EntityRecord.Create(Product, new Dictionary<string, object?>(), forCalculation: true), input));
        var withId = new EntitySchema("Catalogue.WithId", [new("id", FieldKind.Id)]);
        Assert.Throws<ArgumentException>(() => new HandlerInput("Catalogue.WithId", record, EntityRecord.Create(withId, new Dictionary<string, object?>())));
    }

    [Fact]
    public void ContractSchemaForTheNewKinds()
    {
        var handler = ApplyPriceChangeSchema;
        Assert.Equal(ContractKind.CommandHandler, handler.Kind);
        Assert.Same(RepriceInput, handler.Commands["Catalogue.RepriceProduct"]);
        Assert.Null(handler.Targets);
        Assert.Empty(new ContractSchema("Catalogue.Lonely", ContractKind.CommandHandler, Product, null).Commands);
        Assert.Empty(new ContractSchema("X.R", ContractKind.Rule, Product, null).Commands);

        var subscriber = RecordPriceChangeSchema;
        Assert.Equal(ContractKind.EventHandler, subscriber.Kind);
        Assert.Same(ProductRepriced, subscriber.Input);
        Assert.Same(CatalogueTargets, subscriber.Targets);
        Assert.Empty(subscriber.Commands);

        var commands = new Dictionary<string, EntitySchema> { ["Catalogue.RepriceProduct"] = RepriceInput };
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.H", ContractKind.CommandHandler, Product, FieldKind.Bool));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.H", ContractKind.CommandHandler, Product, null, targets: CatalogueTargets));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.H", ContractKind.CommandHandler, Product, null,
            commands: new Dictionary<string, EntitySchema> { ["Catalogue.Other"] = RepriceInput }));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.H", ContractKind.CommandHandler, Product, null,
            commands: new Dictionary<string, EntitySchema> { ["Catalogue.Product"] = Product }));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.E", ContractKind.EventHandler, ProductRepriced, null));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.E", ContractKind.EventHandler, ProductRepriced, FieldKind.Bool, targets: CatalogueTargets));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.E", ContractKind.EventHandler, ProductRepriced, null, commands, CatalogueTargets));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.E", ContractKind.EventHandler, Product, null, targets: CatalogueTargets));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.R", ContractKind.Rule, Product, null, commands));
        Assert.Throws<ArgumentException>(() => new ContractSchema("X.C", ContractKind.Calculation, Product, FieldKind.Bool, targets: CatalogueTargets));
        Assert.Equal(["calculation", "rule", "commandHandler", "eventHandler", "approverResolver", "rowFilter"], Enum.GetValues<ContractKind>().Select(InvocationResult.KindName));
    }
}
