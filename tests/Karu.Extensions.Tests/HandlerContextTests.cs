using System.Text.Json;
using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class HandlerContextTests
{
    sealed class TwoArgument : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
            HandlerResult.Ok.Set("price", record.Get<decimal>("price") * (100 + input.Get<decimal>("percent")) / 100);
    }

    sealed class ContextForm : CommandHandler
    {
        public string? SeenRequestId;
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            SeenRequestId = context.RequestId;
            return HandlerResult.Ok.Set("name", context.RequestId);
        }
    }

    sealed class Neither : CommandHandler { }

    sealed class Port(string name) : IPortClient
    {
        string IPortClient.Port => name;
        public PortValues Call(string operation, IReadOnlyDictionary<string, object?> input) => throw new NotSupportedException();
    }

    static EntityRecord Product100() => EntityRecord.Create(TestSchemas.Product, new Dictionary<string, object?> { ["id"] = 7L, ["price"] = 100.00m });
    static EntityRecord Percent(decimal p) => EntityRecord.Create(RepriceInput, new Dictionary<string, object?> { ["percent"] = p });

    // ---- 2.3 handler base ----

    [Fact]
    public void ExistingHandlerUnchanged()
    {
        var handler = new TwoArgument();
        var direct = handler.Handle(Product100(), Percent(10m));
        var viaContext = handler.Handle(Product100(), Percent(10m), HandlerContext.None);
        var viaInterface = ((ICommandHandler)handler).Handle(Product100(), Percent(10m), HandlerContext.None);
        foreach (var result in new[] { direct, viaContext, viaInterface })
        {
            Assert.True(result.Valid);
            var change = Assert.Single(result.Changes);
            Assert.Equal(("price", 110.00m), (change.Key, (decimal)change.Value!));
        }
    }

    [Fact]
    public void ContextFormHandlerReceivesTheRequestId()
    {
        var handler = new ContextForm();
        var context = new HandlerContext("0192f5c8", _ => throw new InvalidOperationException());
        var result = ((ICommandHandler)handler).Handle(Product100(), Percent(10m), context);
        Assert.Equal("0192f5c8", handler.SeenRequestId);
        Assert.Equal("0192f5c8", Assert.Single(result.Changes).Value);
    }

    [Fact]
    public void ContextFormHandlerFallsBackToNothingInTheTwoArgumentForm()
    {
        var e = Assert.Throws<NotImplementedException>(() => new ContextForm().Handle(Product100(), Percent(10m)));
        Assert.Equal("ContextForm overrides neither Handle method.", e.Message);
    }

    [Fact]
    public void OverridingNeitherThrowsFromBothForms()
    {
        var message = "Neither overrides neither Handle method.";
        Assert.Equal(message, Assert.Throws<NotImplementedException>(() => new Neither().Handle(Product100(), Percent(1m))).Message);
        Assert.Equal(message, Assert.Throws<NotImplementedException>(() => new Neither().Handle(Product100(), Percent(1m), HandlerContext.None)).Message);
        Assert.Equal(message, Assert.Throws<NotImplementedException>(() => ((ICommandHandler)new Neither()).Handle(Product100(), Percent(1m), HandlerContext.None)).Message);
    }

    [Fact]
    public void BothHandleMethodsAreVirtual()
    {
        var methods = typeof(CommandHandler).GetMethods().Where(m => m.Name == "Handle").ToList();
        Assert.Equal(2, methods.Count);
        Assert.All(methods, m => Assert.True(m.IsVirtual && !m.IsAbstract && !m.IsFinal));
    }

    [Fact]
    public void ContextResolvesPortsThroughTheSuppliedFunction()
    {
        var asked = new List<string>();
        var context = new HandlerContext("r", name => { asked.Add(name); return name == "TaxRegistry" ? new Port("Customers.TaxRegistry") : throw new InvalidOperationException("no " + name); });
        Assert.Equal("Customers.TaxRegistry", context.Port("TaxRegistry").Port);
        Assert.Equal("no Other", Assert.Throws<InvalidOperationException>(() => context.Port("Other")).Message);
        Assert.Equal(["TaxRegistry", "Other"], asked);
        Assert.Throws<ArgumentException>(() => context.Port(""));
        Assert.Throws<InvalidOperationException>(() => new HandlerContext("r", _ => null!).Port("X"));
        Assert.Throws<ArgumentNullException>(() => new HandlerContext("r", null!));
    }

    [Fact]
    public void NoneDeclaresNoPorts()
    {
        Assert.Null(HandlerContext.None.RequestId);
        Assert.Same(HandlerContext.None, HandlerContext.None);
        var e = Assert.Throws<InvalidOperationException>(() => HandlerContext.None.Port("Customers.TaxRegistry"));
        Assert.Equal("Port 'Customers.TaxRegistry' cannot be used: this handler call declares no ports (add the port to the contract's uses).", e.Message);
    }

    // ---- 2.4 wire format ----

    const string Plain =
        """{"command":"Catalogue.RepriceProduct","record":{"id":7,"sku":"TV-55","name":null,"price":100.00,"warrantyMonths":null,"active":null,"releasedOn":null,"updatedAt":null,"status":null,"brand":{"id":3,"display":"Lumina"},"premium":false},"input":{"percent":10}}""";

    static EntityRecord Record() => EntityRecord.Create(TestSchemas.Product, new Dictionary<string, object?>
    {
        ["id"] = 7L, ["sku"] = "TV-55", ["price"] = 100.00m, ["brand"] = new RecordRef(3, "Lumina"), ["premium"] = false,
    });

    [Fact]
    public void HandlerInputJsonIsByteIdenticalWithoutTheNewProperties()
    {
        var input = new HandlerInput("Catalogue.RepriceProduct", Record(), Percent(10m));
        Assert.Equal(Plain, input.ToString());
        Assert.Equal(Plain, input.ToJson().GetRawText());
        Assert.Null(input.RequestId);
        Assert.Null(input.Invocation);
        Assert.Null(input.Subscriber);
        var back = HandlerInput.FromJson(Json(Plain), TestSchemas.Product, RepriceInput);
        Assert.Equal(Plain, back.ToString());
    }

    [Fact]
    public void HandlerInputRoundTripsWithTheNewProperties()
    {
        var input = new HandlerInput("Catalogue.RepriceProduct", Record(), Percent(10m), "0192f5c8a3b07a2b", 2, "Catalogue.OnRepriced");
        var text = input.ToString();
        Assert.Equal(Plain[..^1] + ""","requestId":"0192f5c8a3b07a2b","invocation":2,"subscriber":"Catalogue.OnRepriced"}""", text);
        var back = HandlerInput.FromJson(Json(text), TestSchemas.Product, RepriceInput);
        Assert.Equal(("0192f5c8a3b07a2b", 2, "Catalogue.OnRepriced"), (back.RequestId, back.Invocation, back.Subscriber));
        Assert.Equal(text, back.ToString());
        Assert.Equal("Catalogue.RepriceProduct", HandlerInput.ReadCommand(Json(text)));
        // Each property is written only when set.
        var only = new HandlerInput("Catalogue.RepriceProduct", Record(), Percent(10m), requestId: "r1").ToString();
        Assert.Equal(Plain[..^1] + ""","requestId":"r1"}""", only);
        var invocationOnly = new HandlerInput("Catalogue.RepriceProduct", Record(), Percent(10m), invocation: 1).ToString();
        Assert.EndsWith(""","invocation":1}""", invocationOnly);
        Assert.DoesNotContain("requestId", invocationOnly);
        Assert.DoesNotContain("subscriber", invocationOnly);
    }

    [Fact]
    public void HandlerInputRefusesBadNewProperties()
    {
        Assert.Throws<ArgumentException>(() => new HandlerInput("Catalogue.RepriceProduct", Record(), Percent(1m), requestId: ""));
        Assert.Throws<ArgumentException>(() => new HandlerInput("Catalogue.RepriceProduct", Record(), Percent(1m), invocation: 0));
        Assert.Throws<ArgumentException>(() => new HandlerInput("Catalogue.RepriceProduct", Record(), Percent(1m), subscriber: ""));
        foreach (var bad in new[] { "\"requestId\":1", "\"requestId\":\"\"", "\"invocation\":0", "\"invocation\":\"1\"", "\"invocation\":1.5", "\"subscriber\":null", "\"subscriber\":\"\"" })
        {
            var text = Plain[..^1] + "," + bad + "}";
            Assert.Throws<WireFormatException>(() => HandlerInput.FromJson(Json(text), TestSchemas.Product, RepriceInput));
        }
        Assert.Throws<WireFormatException>(() => HandlerInput.FromJson(Json(Plain[..^1] + ",\"requestid\":\"x\"}"), TestSchemas.Product, RepriceInput));
        Assert.Throws<WireFormatException>(() => HandlerInput.FromJson(Json(Plain[..^1] + ",\"invocation\":1,\"invocation\":2}"), TestSchemas.Product, RepriceInput));
    }

    [Fact]
    public void PortFailureWritesAndReadsThePort()
    {
        var result = InvocationResult.ForPortFailure("Customers.VerifyTaxNumber", ContractKind.CommandHandler,
            "Customers.TaxRegistry.Verify timed out after 5 s. TimeoutException: gone", "Customers.TaxRegistry");
        var json = result.ToJson();
        Assert.Equal("""{"contract":"Customers.VerifyTaxNumber","kind":"commandHandler","failure":"Customers.TaxRegistry.Verify timed out after 5 s. TimeoutException: gone","port":"Customers.TaxRegistry"}""", json);
        var back = InvocationResult.FromJson(json);
        Assert.Equal("Customers.TaxRegistry", back.Port);
        Assert.Equal(result.Failure, back.Failure);
        Assert.Equal(ContractKind.CommandHandler, back.Kind);
        Assert.Equal(json, back.ToJson());
        Assert.Throws<ArgumentException>(() => InvocationResult.ForPortFailure("C", null, "x", ""));
        Assert.Throws<ArgumentException>(() => InvocationResult.ForPortFailure("C", null, "", "A.B"));
    }

    [Fact]
    public void OtherResultsNeverCarryAPort()
    {
        var results = new[]
        {
            InvocationResult.ForFailure("C.X", ContractKind.CommandHandler, "boom"),
            InvocationResult.ForOutcome("C.R", []),
            InvocationResult.ForHandler("C.H", [], []),
            InvocationResult.ForValue("C.V", Json("1")),
            InvocationResult.ForApprovers("C.A", ["u"]),
            InvocationResult.ForRowFilter("C.F", null),
            InvocationResult.ForSubscriber("C.S", null, []),
        };
        foreach (var r in results)
        {
            Assert.Null(r.Port);
            Assert.DoesNotContain("\"port\"", r.ToJson());
            Assert.Null(InvocationResult.FromJson(r.ToJson()).Port);
        }
        Assert.Equal("""{"contract":"C.X","kind":"commandHandler","failure":"boom"}""", results[0].ToJson());
        // A port on anything but a failure is refused.
        Assert.Throws<WireFormatException>(() => InvocationResult.FromJson("""{"contract":"C.H","kind":"commandHandler","valid":true,"errors":[],"changes":{},"port":"A.B"}"""));
        Assert.Throws<WireFormatException>(() => InvocationResult.FromJson("""{"contract":"C.X","failure":"boom","port":""}"""));
        Assert.Throws<WireFormatException>(() => InvocationResult.FromJson("""{"contract":"C.X","failure":"boom","port":1}"""));
    }

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }
}
