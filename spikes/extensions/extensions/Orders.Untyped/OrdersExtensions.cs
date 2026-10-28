using Karu.Sdk;

namespace Orders.Untyped;

[KaruContract("OrderTotal")]
public sealed class OrderTotal : Calculation<decimal>
{
    public override decimal Calculate(Record order) =>
        order.Children("lines").Sum(line => line.Get<int>("quantity") * line.Get<decimal>("unitPrice"));
}

[KaruContract("HasAtLeastOneLine")]
public sealed class HasAtLeastOneLine : Rule
{
    public override RuleResult Check(Record order) =>
        order.Children("lines").Count > 0
            ? RuleResult.Ok
            : RuleResult.Fail("lines", "An order needs at least one line.");
}
