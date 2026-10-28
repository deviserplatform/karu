using Karu.Model.Orders;
using Karu.Sdk;

namespace Orders.Typed;

// Contract name, kind, input entity and output type all come from the generated base class.
public sealed class OrderTotal : OrderTotalCalculation
{
    public override decimal Calculate(Order order) =>
        order.Lines.Sum(line => line.Quantity * line.UnitPrice);
}

public sealed class HasAtLeastOneLine : HasAtLeastOneLineRule
{
    public override RuleResult Check(Order order) =>
        order.Lines.Count > 0
            ? RuleResult.Ok
            : RuleResult.Fail(Order.Fields.Lines, "An order needs at least one line.");
}
