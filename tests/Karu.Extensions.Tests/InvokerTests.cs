using System.Text.Json;
using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

[KaruContract("Catalogue.IsPremium")]
public sealed class IsPremium : Calculation<bool>
{
    public int Calls;
    public override bool Calculate(EntityRecord record)
    {
        Calls++;
        return record.Get<decimal>("price") >= 1000m;
    }
}

[KaruContract("Catalogue.PremiumNeedsWarranty")]
public sealed class PremiumNeedsWarranty : Rule
{
    public override RuleResult Check(EntityRecord record) =>
        record.Get<decimal>("price") >= 1000m && record.Get<int>("warrantyMonths") < 12
            ? RuleResult.Fail("warrantyMonths", "Premium products need at least 12 warranty months.")
            : RuleResult.Ok;
}

[KaruContract("Catalogue.BigTotal")]
public sealed class BigTotal : Calculation<decimal>
{
    public override decimal Calculate(EntityRecord record) => 3703703670370390.32m;
}

[KaruContract("Catalogue.NoLabel")]
public sealed class NoLabel : Calculation<string?>
{
    public override string? Calculate(EntityRecord record) => null;
}

[KaruContract("Catalogue.Throws")]
public sealed class Throws : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => throw new InvalidOperationException("boom");
}

[KaruContract("Catalogue.ReadsPremium")]
public sealed class ReadsPremium : Calculation<bool>
{
    public override bool Calculate(EntityRecord record) => record.Get<bool?>("premium") ?? false;
}

[KaruContract("Catalogue.WrongField")]
public sealed class WrongField : Rule
{
    public override RuleResult Check(EntityRecord record) => RuleResult.Fail("warranty", "Too short.");
}

[KaruContract("Catalogue.Several")]
public sealed class Several : Rule
{
    public override RuleResult Check(EntityRecord record) =>
        RuleResult.Fail(new RuleError(null, "The record is incomplete."), new RuleError("name", "Name is too short."));
}

[KaruContract("Catalogue.WrongOutput")]
public sealed class WrongOutput : ICalculation
{
    public Type OutputType => typeof(string);
    public object? Calculate(EntityRecord record) => "yes";
}

public class InvokerTests
{
    static ContractSchema Calc(string name, FieldKind output) => new("Catalogue." + name, ContractKind.Calculation, Product, output);
    static ContractSchema RuleOn(string name) => new("Catalogue." + name, ContractKind.Rule, Product, null);

    readonly IsPremium _isPremium = new();
    readonly InProcessInvoker _invoker;

    public InvokerTests() => _invoker = new InProcessInvoker(
    [
        new BoundContract(Calc("IsPremium", FieldKind.Bool), _isPremium),
        new BoundContract(RuleOn("PremiumNeedsWarranty"), new PremiumNeedsWarranty()),
        new BoundContract(Calc("BigTotal", FieldKind.Decimal), new BigTotal()),
        new BoundContract(Calc("NoLabel", FieldKind.String), new NoLabel()),
        new BoundContract(Calc("Throws", FieldKind.Bool), new Throws()),
        new BoundContract(Calc("ReadsPremium", FieldKind.Bool), new ReadsPremium()),
        new BoundContract(RuleOn("WrongField"), new WrongField()),
        new BoundContract(RuleOn("Several"), new Several()),
        new BoundContract(Calc("WrongOutput", FieldKind.Bool), new WrongOutput()),
    ]);

    InvocationResult Invoke(string contract, string input)
    {
        var task = _invoker.InvokeAsync(contract, Json(input));
        Assert.True(task.IsCompletedSuccessfully); // engines call it with GetAwaiter().GetResult()
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void CalculationImplementation()
    {
        Assert.True(new IsPremium().Calculate(Record("""{"price":1299.00}""", forCalculation: true)));
        Assert.Equal(typeof(bool), ((ICalculation)new IsPremium()).OutputType);

        var result = Invoke("Catalogue.IsPremium", """{"id":null,"price":1299.00,"warrantyMonths":24}""");
        Assert.Null(result.Failure);
        Assert.Equal(ContractKind.Calculation, result.Kind);
        Assert.Equal("Catalogue.IsPremium", result.Contract);
        Assert.True(result.Value!.Value.GetBoolean());
        Assert.Null(result.Valid);
        Assert.Empty(result.Errors);
        Assert.Equal("""{"contract":"Catalogue.IsPremium","kind":"calculation","value":true}""", result.ToJson());
        Assert.False(Invoke("Catalogue.IsPremium", """{"price":999.99}""").Value!.Value.GetBoolean());
    }

    [Fact]
    public void ErrorOnAField()
    {
        var result = Invoke("Catalogue.PremiumNeedsWarranty", """{"price":1500.00,"warrantyMonths":6,"premium":true}""");
        Assert.Null(result.Failure);
        Assert.Equal(ContractKind.Rule, result.Kind);
        Assert.False(result.Valid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(new RuleError("warrantyMonths", "Premium products need at least 12 warranty months."), error);
        Assert.Null(result.Value);

        var ok = Invoke("Catalogue.PremiumNeedsWarranty", """{"price":1500.00,"warrantyMonths":12}""");
        Assert.True(ok.Valid);
        Assert.Empty(ok.Errors);
        Assert.Equal("""{"contract":"Catalogue.PremiumNeedsWarranty","kind":"rule","valid":true,"errors":[]}""", ok.ToJson());
    }

    [Fact]
    public void RuleOutcomeRoundTrip()
    {
        var first = Invoke("Catalogue.PremiumNeedsWarranty", """{"price":1500.00,"warrantyMonths":6}""").ToJson();
        var second = InvocationResult.FromJson(first).ToJson();
        Assert.Equal(first, second);
        Assert.Equal(
            """{"contract":"Catalogue.PremiumNeedsWarranty","kind":"rule","valid":false,"errors":[{"field":"warrantyMonths","message":"Premium products need at least 12 warranty months."}]}""",
            first);
        var back = InvocationResult.FromJson(first);
        Assert.False(back.Valid);
        Assert.Equal("warrantyMonths", Assert.Single(back.Errors).Field);
    }

    [Fact]
    public void EveryResultShapeRoundTrips()
    {
        foreach (var (contract, input) in new[]
        {
            ("Catalogue.IsPremium", """{"price":1}"""), ("Catalogue.BigTotal", "{}"), ("Catalogue.NoLabel", "{}"),
            ("Catalogue.Throws", "{}"), ("Catalogue.Several", "{}"), ("Catalogue.Nope", "{}"),
        })
        {
            var first = Invoke(contract, input).ToJson();
            Assert.Equal(first, InvocationResult.FromJson(first).ToJson());
            using var doc = JsonDocument.Parse(first);
            Assert.Equal(first, InvocationResult.FromJson(doc.RootElement).ToJson());
        }
        Assert.Equal(
            """{"contract":"Catalogue.Several","kind":"rule","valid":false,"errors":[{"field":null,"message":"The record is incomplete."},{"field":"name","message":"Name is too short."}]}""",
            Invoke("Catalogue.Several", "{}").ToJson());
    }

    [Fact]
    public void ExactDecimalThroughTheInvoker()
    {
        var result = Invoke("Catalogue.BigTotal", "{}");
        Assert.Equal("3703703670370390.32", result.Value!.Value.GetRawText());
        Assert.Equal(3703703670370390.32m, WireFormat.Read(FieldKind.Decimal, result.Value.Value));
        Assert.Equal("""{"contract":"Catalogue.BigTotal","kind":"calculation","value":3703703670370390.32}""", result.ToJson());
        Assert.Equal("3703703670370390.32", InvocationResult.FromJson(result.ToJson()).Value!.Value.GetRawText());
    }

    [Fact]
    public void CalculationReturningNullGivesJsonNull()
    {
        var result = Invoke("Catalogue.NoLabel", "{}");
        Assert.Null(result.Failure);
        Assert.NotNull(result.Value);
        Assert.Equal(JsonValueKind.Null, result.Value!.Value.ValueKind);
        Assert.Equal("""{"contract":"Catalogue.NoLabel","kind":"calculation","value":null}""", result.ToJson());
        Assert.Equal(JsonValueKind.Null, InvocationResult.FromJson(result.ToJson()).Value!.Value.ValueKind);
    }

    [Fact]
    public void ExceptionBecomesAFailure()
    {
        var result = Invoke("Catalogue.Throws", "{}");
        Assert.Equal("Contract 'Catalogue.Throws' failed: boom", result.Failure);
        Assert.Equal(ContractKind.Calculation, result.Kind);
        Assert.Null(result.Value);
        Assert.Null(result.Valid);
        Assert.Equal("""{"contract":"Catalogue.Throws","kind":"calculation","failure":"Contract 'Catalogue.Throws' failed: boom"}""", result.ToJson());
    }

    [Fact]
    public void ErrorOnAnUnknownField()
    {
        var result = Invoke("Catalogue.WrongField", """{"price":1}""");
        Assert.Equal("Contract 'Catalogue.WrongField' failed: the rule reported an error on 'warranty', which 'Catalogue.Product' does not have.",
            result.Failure);
        Assert.Null(result.Valid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void UnknownContractGivesAFailure()
    {
        var result = Invoke("Catalogue.Nope", "{}");
        Assert.Equal("Contract 'Catalogue.Nope' is not bound in this invoker.", result.Failure);
        Assert.Null(result.Kind);
        Assert.Equal("""{"contract":"Catalogue.Nope","failure":"Contract 'Catalogue.Nope' is not bound in this invoker."}""", result.ToJson());
    }

    [Fact]
    public void UnknownInputPropertyIsAFailureAndTheExtensionIsNotCalled()
    {
        var result = Invoke("Catalogue.IsPremium", """{"price":1299.00,"colour":"red"}""");
        Assert.StartsWith("Contract 'Catalogue.IsPremium' failed: Entity 'Catalogue.Product' has no field 'colour'.", result.Failure);
        Assert.Equal(0, _isPremium.Calls);
    }

    [Fact]
    public void CalculationReadingAComputedFieldFails()
    {
        Assert.Equal("Contract 'Catalogue.ReadsPremium' failed: Catalogue.Product.premium is calculated; calculations cannot read it.",
            Invoke("Catalogue.ReadsPremium", """{"price":1}""").Failure);
        Assert.Equal("Contract 'Catalogue.IsPremium' failed: Catalogue.Product.premium is calculated; a calculation's input cannot hold it.",
            Invoke("Catalogue.IsPremium", """{"price":1,"premium":true}""").Failure);
        Assert.Equal(0, _isPremium.Calls);
    }

    [Fact]
    public void ValueOfTheWrongTypeIsAFailure() =>
        Assert.Equal("Contract 'Catalogue.WrongOutput' failed: the calculation returned String, but the contract's output is bool.",
            Invoke("Catalogue.WrongOutput", "{}").Failure);

    [Fact]
    public void BadInputJsonIsAFailure() =>
        Assert.Equal("Contract 'Catalogue.IsPremium' failed: the input for 'Catalogue.Product' must be a JSON object, not String",
            Invoke("Catalogue.IsPremium", "\"x\"").Failure);

    [Fact]
    public void CancelledTokenGivesACancelledTask()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.True(_invoker.InvokeAsync("Catalogue.IsPremium", Json("{}"), cts.Token).IsCanceled);
    }

    [Fact]
    public void BindingGuards()
    {
        Assert.Throws<ArgumentException>(() => new BoundContract(Calc("IsPremium", FieldKind.Bool), new PremiumNeedsWarranty()));
        Assert.Throws<ArgumentException>(() => new BoundContract(RuleOn("PremiumNeedsWarranty"), new IsPremium()));
        Assert.Throws<ArgumentException>(() => new InProcessInvoker(
            [new BoundContract(Calc("IsPremium", FieldKind.Bool), new IsPremium()), new BoundContract(Calc("IsPremium", FieldKind.Bool), new IsPremium())]));
        Assert.Contains("Catalogue.IsPremium", _invoker.Contracts);
        Assert.Empty(new InProcessInvoker([]).Contracts);
    }

    [Fact]
    public void AttributeAndResultHelpers()
    {
        var attribute = (KaruContractAttribute)Attribute.GetCustomAttribute(typeof(IsPremium), typeof(KaruContractAttribute))!;
        Assert.Equal("Catalogue.IsPremium", attribute.QualifiedName);
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(typeof(KaruContractAttribute), typeof(AttributeUsageAttribute))!;
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
        Assert.True(usage.Inherited);
        Assert.True(RuleResult.Ok.Valid);
        Assert.Throws<ArgumentException>(() => RuleResult.Fail());
        Assert.Throws<ArgumentException>(() => new RuleError("x", ""));
    }

    [Fact]
    public void MalformedResultsAreRefused()
    {
        foreach (var json in new[]
        {
            """{"contract":"C","kind":"calculation"}""",
            """{"contract":"C","kind":"calculation","value":1,"failure":"x"}""",
            """{"contract":"C","kind":"rule","value":1}""",
            """{"contract":"C","kind":"rule","valid":true,"errors":[{"field":"a","message":"m"}]}""",
            """{"contract":"C","kind":"rule","valid":false,"errors":[]}""",
            """{"contract":"C","kind":"rule","valid":false}""",
            """{"contract":"C","kind":"handler","failure":"x"}""",
            """{"kind":"rule","failure":"x"}""",
            """{"contract":"C","failure":"x","extra":1}""",
            "[]",
            "not json",
        })
            Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(json));
    }
}
