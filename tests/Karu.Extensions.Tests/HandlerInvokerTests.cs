using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using ContractKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions.Tests;

// Handlers and subscribers of this test assembly, bound by hand to the handlers fixture's schemas (no attribute: the
// matcher never binds them; in MatchingTests.ClassesOfALoadedAssembly they are KARU920 problems, which it ignores).

/// <summary>Sets a reference as a RecordRef (the change holds its id), an enum and a null.</summary>
public sealed class SetsBrand : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        HandlerResult.Ok.Set("brand", new RecordRef(4, "Lumina")).Set("status", "Active").Set("changedAt", null);
}

/// <summary>Refuses with two errors in order.</summary>
public sealed class Refuses : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        HandlerResult.Fail(new RuleError("price", "Price changes need a reason."), new RuleError(null, "Not today."));
}

/// <summary>Creates an entity name one letter off.</summary>
public sealed class CreatesPriceChang : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok.Create("PriceChang", new Dictionary<string, object?>());
}

/// <summary>Creates a PriceChange with a price of the wrong type.</summary>
public sealed class CreatesTextPrice : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("PriceChange", new Dictionary<string, object?> { ["price"] = "cheap" });
}

/// <summary>Runs a custom command with an input it does not declare.</summary>
public sealed class RunsWithPercnt : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Run("RepriceProduct", e.SourceId, new Dictionary<string, object?> { ["percnt"] = 1m });
}

/// <summary>The invoker on command handlers and event subscribers (add-handlers-and-events design D6), on the
/// <c>handlers</c> fixture's metamodel and extension project.</summary>
public sealed class HandlerInvokerTests
{
    static readonly (AppModel Model, IExtensionInvoker Invoker) Loaded = LoadHandlers();

    static (AppModel, IExtensionInvoker) LoadHandlers()
    {
        var (_, model) = Fixture.Build(HandlerMatchingTests.Handlers);
        var result = Fixture.Load(HandlerMatchingTests.Handlers);
        Assert.Empty(result.Diagnostics);
        return (model, result.Invoker!);
    }

    static AppModel Model => Loaded.Model;

    static ContractSchema Schema(string contract) => SchemaMap.Contract(Model.FindContract(contract)!, Model);

    static EntitySchema Product => SchemaMap.Entity(Model.FindEntity("Catalogue.Product")!);

    static EntitySchema InputOf(string command) =>
        SchemaMap.CommandInput(Model.Commands.Single(c => c.QualifiedName == command));

    static EntitySchema Repriced => SchemaMap.Event(Model.FindEvent("Catalogue.ProductRepriced")!);

    static EntityRecord ProductRecord(decimal price = 100.00m) => EntityRecord.Create(Product, new Dictionary<string, object?>
    {
        ["id"] = 7L, ["sku"] = "TV-55", ["price"] = price, ["brand"] = new RecordRef(3, "Vista"), ["status"] = "Active",
        ["premium"] = price >= 1000m,
    });

    static JsonElement HandlerCall(string command, IReadOnlyDictionary<string, object?>? input = null) =>
        new HandlerInput(command, ProductRecord(), EntityRecord.Create(InputOf(command), input ?? new Dictionary<string, object?>())).ToJson();

    static JsonElement Event(decimal price = 110.00m, decimal percent = 10m) =>
        EventRecord.Create(Repriced, "Catalogue.Product", 7, new Dictionary<string, object?>
        {
            ["sku"] = "TV-55", ["price"] = price, ["percent"] = percent,
        }).ToJson();

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    static InvocationResult Invoke(string contract, JsonElement input) =>
        Loaded.Invoker.InvokeAsync(contract, input).GetAwaiter().GetResult();

    static InvocationResult InvokeBound(ContractSchema schema, object implementation, JsonElement input) =>
        new InProcessInvoker([new BoundContract(schema, implementation)]).InvokeAsync(schema.QualifiedName, input).GetAwaiter().GetResult();

    static string Failure(string contract, string message) => $"Contract '{contract}' failed: {message}";

    // ---- 5.1 schema map ----

    [Fact]
    public void CommandHandlerSchemaListsEveryCommandThatNamesIt()
    {
        var schema = Schema("Catalogue.ApplyPriceChange");
        Assert.Equal(ContractKind.CommandHandler, schema.Kind);
        Assert.Null(schema.Output);
        Assert.Null(schema.Targets);
        Assert.Equal("Catalogue.Product", schema.Input.QualifiedName);
        Assert.Equal(Product.Fields, schema.Input.Fields);
        Assert.Equal(["Catalogue.DiscountProduct", "Catalogue.RepriceProduct"], schema.Commands.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([new FieldSchema("percent", FieldKind.Decimal)], schema.Commands["Catalogue.RepriceProduct"].Fields);
        Assert.Equal([new FieldSchema("percent", FieldKind.Decimal), new FieldSchema("reason", FieldKind.String)],
            schema.Commands["Catalogue.DiscountProduct"].Fields);
        Assert.All(schema.Commands, c => Assert.Equal(c.Key, c.Value.QualifiedName));
        Assert.All(schema.Commands.Values, c => Assert.Null(c.IdField));

        var single = Schema("Catalogue.SetsPrise");
        var only = Assert.Single(single.Commands);
        Assert.Equal("Catalogue.ChangePrise", only.Key);
        Assert.Empty(only.Value.Fields);
    }

    [Fact]
    public void EventHandlerSchemaHasTheEventAndItsFeaturesTargets()
    {
        var schema = Schema("Catalogue.RecordPriceChange");
        Assert.Equal(ContractKind.EventHandler, schema.Kind);
        Assert.Null(schema.Output);
        Assert.Empty(schema.Commands);
        Assert.Equal("Catalogue.ProductRepriced", schema.Input.QualifiedName);
        Assert.Null(schema.Input.IdField);
        Assert.Equal([new FieldSchema("sku", FieldKind.String), new FieldSchema("price", FieldKind.Decimal), new FieldSchema("percent", FieldKind.Decimal)],
            schema.Input.Fields);

        var targets = schema.Targets!;
        Assert.Equal(("catalogue", "Catalogue"), (targets.Feature, targets.Qualifier));
        Assert.Equal(["Catalogue.Product", "Catalogue.Brand", "Catalogue.PriceChange"], targets.Entities.Select(e => e.QualifiedName));
        Assert.Equal(SchemaMap.Entity(Model.FindEntity("Catalogue.PriceChange")!).Fields, targets.FindEntity("Catalogue.PriceChange")!.Fields);
        // Custom commands only, in declaration order: the explicit kind: update UpdateBrand is not a target.
        Assert.Equal(
            ["Catalogue.RepriceProduct", "Catalogue.DiscountProduct", "Catalogue.ChangePrise", "Catalogue.ChangeId", "Catalogue.ChangePremium",
             "Catalogue.ChangePriceText", "Catalogue.RefusePrise", "Catalogue.CrashProduct"],
            targets.Commands.Select(c => c.Command));
        Assert.Null(targets.FindCommand("Catalogue.UpdateBrand"));
        Assert.All(targets.Commands, c => Assert.Equal("Catalogue.Product", c.Entity));
        Assert.Equal(["percent", "reason"], targets.FindCommand("Catalogue.DiscountProduct")!.Input.Fields.Select(f => f.Name));
    }

    [Fact]
    public void EveryContractKindMaps()
    {
        Assert.Equal(ContractKind.Calculation, SchemaMap.Kind(Karu.Metamodel.ContractKind.Calculation));
        Assert.Equal(ContractKind.Rule, SchemaMap.Kind(Karu.Metamodel.ContractKind.Rule));
        Assert.Equal(ContractKind.CommandHandler, SchemaMap.Kind(Karu.Metamodel.ContractKind.CommandHandler));
        Assert.Equal(ContractKind.EventHandler, SchemaMap.Kind(Karu.Metamodel.ContractKind.EventHandler));
        var calc = Schema("Catalogue.IsPremium");
        Assert.Equal((ContractKind.Calculation, FieldKind.Bool, "Catalogue.Product"), (calc.Kind, calc.Output!.Value, calc.Input.QualifiedName));
    }

    // ---- 5.3 command handlers ----

    [Fact]
    public void RepriceReturnsThePriceChange()
    {
        var result = Invoke("Catalogue.ApplyPriceChange", HandlerCall("Catalogue.RepriceProduct", new Dictionary<string, object?> { ["percent"] = 10m }));
        var json = result.ToJson();
        Assert.Equal("""{"contract":"Catalogue.ApplyPriceChange","kind":"commandHandler","valid":true,"errors":[],"changes":{"price":110.00}}""", json);
        Assert.Equal(json, InvocationResult.FromJson(json).ToJson());
    }

    [Fact]
    public void TwoCommandsShareAHandler()
    {
        // DiscountProduct: the handler sees its command name and reads its own input reason.
        var discount = Invoke("Catalogue.ApplyPriceChange", HandlerCall("Catalogue.DiscountProduct",
            new Dictionary<string, object?> { ["percent"] = 10m, ["reason"] = "Clearance" }));
        Assert.Equal("""{"price":90.00}""", ChangesJson(discount));
        var noReason = Invoke("Catalogue.ApplyPriceChange", HandlerCall("Catalogue.DiscountProduct",
            new Dictionary<string, object?> { ["percent"] = 10m }));
        Assert.Equal([new RuleError(null, "A discount needs a reason.")], noReason.Errors);

        // RepriceProduct's input record has only percent: reason is not one of its inputs.
        var withReason = Json("""{"command":"Catalogue.RepriceProduct","record":{"id":7,"sku":"TV-55","price":100.00},"input":{"percent":10,"reason":"x"}}""");
        Assert.Equal(Failure("Catalogue.ApplyPriceChange", "Entity 'Catalogue.RepriceProduct' has no field 'reason'. Known fields: percent."),
            Invoke("Catalogue.ApplyPriceChange", withReason).Failure);
    }

    static string ChangesJson(InvocationResult result)
    {
        Assert.Null(result.Failure);
        Assert.True(result.Valid);
        var json = JsonDocument.Parse(result.ToJson()).RootElement.GetProperty("changes").GetRawText();
        return json;
    }

    [Fact]
    public void CallForACommandThatDoesNotNameTheHandler()
    {
        var result = Invoke("Catalogue.ApplyPriceChange", HandlerCall("Catalogue.ChangePrise"));
        Assert.Equal(ContractKind.CommandHandler, result.Kind);
        Assert.Equal("Contract 'Catalogue.ApplyPriceChange' was called for command 'Catalogue.ChangePrise', which does not name it as its handler.",
            result.Failure);
    }

    [Theory]
    [InlineData("Catalogue.SetsPrise", "Catalogue.ChangePrise", "the handler changed 'prise', which 'Catalogue.Product' does not have.")]
    [InlineData("Catalogue.SetsId", "Catalogue.ChangeId", "the handler changed 'id', the record id.")]
    [InlineData("Catalogue.SetsPremium", "Catalogue.ChangePremium", "the handler changed 'premium', which is computed.")]
    [InlineData("Catalogue.SetsPriceText", "Catalogue.ChangePriceText", "the handler set 'price' to a String, but 'price' is decimal.")]
    [InlineData("Catalogue.FailsOnPrise", "Catalogue.RefusePrise", "the handler reported an error on 'prise', which 'Catalogue.Product' does not have.")]
    [InlineData("Catalogue.ThrowsInHandle", "Catalogue.CrashProduct", "boom")]
    public void BadHandlerResultsAreFailures(string contract, string command, string message)
    {
        var result = Invoke(contract, HandlerCall(command));
        Assert.Equal(ContractKind.CommandHandler, result.Kind);
        Assert.Null(result.Valid);
        Assert.Equal(Failure(contract, message), result.Failure);
        var json = result.ToJson();
        Assert.Equal(json, InvocationResult.FromJson(json).ToJson());
    }

    [Fact]
    public void ChangeOnAnUnknownField()
    {
        var result = Invoke("Catalogue.SetsPrise", HandlerCall("Catalogue.ChangePrise"));
        Assert.Equal("Contract 'Catalogue.SetsPrise' failed: the handler changed 'prise', which 'Catalogue.Product' does not have.", result.Failure);
    }

    [Fact]
    public void ReferenceChangesAreIdsAndOtherKindsConvert()
    {
        var result = InvokeBound(Schema("Catalogue.SetsPrise"), new SetsBrand(), HandlerCall("Catalogue.ChangePrise"));
        Assert.Equal("""{"brand":4,"status":"Active","changedAt":null}""", ChangesJson(result));
        Assert.Equal(["brand", "status", "changedAt"], result.Changes.Select(c => c.Key));
    }

    [Fact]
    public void RefusalKeepsTheErrorsInOrder()
    {
        var result = InvokeBound(Schema("Catalogue.SetsPrise"), new Refuses(), HandlerCall("Catalogue.ChangePrise"));
        Assert.Equal("""{"contract":"Catalogue.SetsPrise","kind":"commandHandler","valid":false,"errors":[{"field":"price","message":"Price changes need a reason."},{"field":null,"message":"Not today."}]}""",
            result.ToJson());
        Assert.Empty(result.Changes);
    }

    [Fact]
    public void HandlerInputIsParsedStrictly()
    {
        var unknownField = Json("""{"command":"Catalogue.RepriceProduct","record":{"id":7,"prise":1},"input":{"percent":10}}""");
        Assert.Equal(Failure("Catalogue.ApplyPriceChange", "Entity 'Catalogue.Product' has no field 'prise'. Did you mean 'price'? Known fields: id, sku, price, brand, status, premium, changedAt."),
            Invoke("Catalogue.ApplyPriceChange", unknownField).Failure);
        var notAnObject = Json("[]");
        Assert.StartsWith("Contract 'Catalogue.ApplyPriceChange' failed: a handler input must be a JSON object",
            Invoke("Catalogue.ApplyPriceChange", notAnObject).Failure);
    }

    // ---- 5.4 event subscribers ----

    [Fact]
    public void SubscriberCreatesAPriceChange()
    {
        var result = Invoke("Catalogue.RecordPriceChange", Event());
        var json = result.ToJson();
        Assert.Equal("""{"contract":"Catalogue.RecordPriceChange","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"Catalogue.PriceChange","values":{"product":7,"price":110.00,"percent":10}}]}""",
            json);
        Assert.Equal(json, InvocationResult.FromJson(json).ToJson());
    }

    [Fact]
    public void WritesComeBackQualifiedAndInOrder()
    {
        var result = Invoke("Catalogue.RecordsAndDiscounts", Event());
        Assert.Equal(
        [
            """{"create":"Catalogue.PriceChange","values":{"product":7,"percent":10,"price":110.00}}""",
            """{"run":"Catalogue.DiscountProduct","id":7,"input":{"percent":5,"reason":"follow-up"}}""",
        ], result.Writes.Select(w => w.ToString()));
        Assert.IsType<WriteRequest.Create>(result.Writes[0]);
        Assert.Equal(7, Assert.IsType<WriteRequest.Run>(result.Writes[1]).Id);
    }

    [Fact]
    public void CreateInAnotherFeature()
    {
        Assert.Equal(Failure("Catalogue.CreatesOrder", "a subscriber writes in its own feature 'catalogue' only; it wrote 'Orders.Order'."),
            Invoke("Catalogue.CreatesOrder", Event()).Failure);
    }

    [Fact]
    public void UnknownFieldInACreate()
    {
        var result = Invoke("Catalogue.CreatesWithPrise", Event());
        Assert.Equal(ContractKind.EventHandler, result.Kind);
        Assert.Equal(Failure("Catalogue.CreatesWithPrise", "Entity 'Catalogue.PriceChange' has no field 'prise'. Did you mean 'price'? Known fields: id, product, price, percent."),
            result.Failure);
    }

    [Fact]
    public void RunningANameThatIsNotACustomCommand()
    {
        Assert.Equal(Failure("Catalogue.RunsUpdateBrand",
                "the subscriber ran 'Catalogue.UpdateBrand', which is not a custom command of feature 'catalogue'. Custom commands: " +
                "Catalogue.RepriceProduct, Catalogue.DiscountProduct, Catalogue.ChangePrise, Catalogue.ChangeId, Catalogue.ChangePremium, " +
                "Catalogue.ChangePriceText, Catalogue.RefusePrise, Catalogue.CrashProduct."),
            Invoke("Catalogue.RunsUpdateBrand", Event()).Failure);
    }

    [Fact]
    public void UnknownEntityGetsADidYouMean()
    {
        Assert.Equal(Failure("Catalogue.RecordPriceChange",
                "the subscriber created 'Catalogue.PriceChang', which is not an entity of feature 'catalogue'; did you mean 'Catalogue.PriceChange'?"),
            InvokeBound(Schema("Catalogue.RecordPriceChange"), new CreatesPriceChang(), Event()).Failure);
    }

    [Fact]
    public void WrongValueTypeAndUnknownInput()
    {
        var schema = Schema("Catalogue.RecordPriceChange");
        Assert.Equal(Failure("Catalogue.RecordPriceChange", "the subscriber set 'price' of 'Catalogue.PriceChange' to a String, but 'price' is decimal."),
            InvokeBound(schema, new CreatesTextPrice(), Event()).Failure);
        Assert.Equal(Failure("Catalogue.RecordPriceChange", "Entity 'Catalogue.RepriceProduct' has no field 'percnt'. Did you mean 'percent'? Known fields: percent."),
            InvokeBound(schema, new RunsWithPercnt(), Event()).Failure);
    }

    [Fact]
    public void RefusalIsInvalidWithOneFieldNullError()
    {
        var result = Invoke("Catalogue.RefusesPriceChange", Event());
        Assert.False(result.Valid);
        var error = Assert.Single(result.Errors);
        Assert.Null(error.Field);
        Assert.Equal("Prices are frozen.", result.Refusal);
        Assert.Empty(result.Writes);
        Assert.Equal("""{"contract":"Catalogue.RefusesPriceChange","kind":"eventHandler","valid":false,"errors":[{"field":null,"message":"Prices are frozen."}]}""",
            result.ToJson());
    }

    [Fact]
    public void EventInputForAnotherEventIsAFailure()
    {
        var other = Json("""{"event":"Catalogue.ProductDiscounted","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55"}}""");
        var result = Invoke("Catalogue.RecordPriceChange", other);
        Assert.Equal(ContractKind.EventHandler, result.Kind);
        Assert.Equal(Failure("Catalogue.RecordPriceChange", "a subscriber input is for event 'Catalogue.ProductDiscounted', not 'Catalogue.ProductRepriced'"),
            result.Failure);
        var unknownField = Json("""{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"prise":1}}""");
        Assert.Equal(Failure("Catalogue.RecordPriceChange", "Entity 'Catalogue.ProductRepriced' has no field 'prise'. Did you mean 'price'? Known fields: sku, price, percent."),
            Invoke("Catalogue.RecordPriceChange", unknownField).Failure);
    }
}
