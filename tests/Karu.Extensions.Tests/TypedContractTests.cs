using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

public sealed class TypedContractTests
{
    private readonly EntitySchema _schema = new("Catalogue.Product", [new FieldSchema("name", FieldKind.String)]);

    [Fact]
    public void CalculationBridgeWrapsRecordAndAllowsNullOutput()
    {
        ICalculation calculation = new NameCalculation();
        var record = EntityRecord.Create(_schema, new Dictionary<string, object?> { ["name"] = "x" });
        Assert.Null(calculation.Calculate(record));
        Assert.Equal(typeof(string), calculation.OutputType);
    }

    [Fact]
    public void RuleBridgePreservesResultAndRejectsWrongEntityBeforeTypedCode()
    {
        var record = EntityRecord.Create(_schema, new Dictionary<string, object?>());
        var rule = new NameRule();
        Assert.Same(rule.Result, ((IRule)rule).Check(record));
        Assert.Throws<ArgumentException>(() => ((IRule)rule).Check(EntityRecord.Create(new("Catalogue.Brand", []), new Dictionary<string, object?>())));
        Assert.True(typeof(Rule<Product>).GetMethod(nameof(Rule.Check), [typeof(EntityRecord)])!.IsFinal);
        Assert.True(typeof(Calculation<Product, string>).GetMethod(nameof(Calculation<string>.Calculate), [typeof(EntityRecord)])!.IsFinal);
    }

    private readonly struct Product : IRecordView<Product>
    {
        public Product(EntityRecord record) { if (record.Entity != "Catalogue.Product") throw new ArgumentException(); Record = record; }
        public EntityRecord Record { get; }
        public static string EntityName => "Catalogue.Product";
        public static Product Wrap(EntityRecord record) => new(record);
    }
    private sealed class NameCalculation : Calculation<Product, string?>
    {
        public override string? Calculate(Product input) => null;
    }
    private sealed class NameRule : Rule<Product>
    {
        public RuleResult Result { get; } = RuleResult.Fail("name", "Name is required.");
        public override RuleResult Check(Product input) => Result;
    }
}
