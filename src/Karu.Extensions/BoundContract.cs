using Karu.Extensions.Sdk;

namespace Karu.Extensions;

/// <summary>A contract bound to its implementation instance (design D7): an <see cref="ICalculation"/> for a
/// calculation, an <see cref="IRule"/> for a rule, an <see cref="ICommandHandler"/> for a command handler and an
/// <see cref="IEventSubscriber"/> for an event handler, an <see cref="IApproverResolver"/> for an approver resolver and an
/// <see cref="IRowFilter"/> for a row filter. The constructor throws on a mismatch.</summary>
public sealed record BoundContract
{
    public BoundContract(ContractSchema Schema, object Implementation)
    {
        ArgumentNullException.ThrowIfNull(Schema);
        ArgumentNullException.ThrowIfNull(Implementation);
        var (fits, kind, contractInterface) = Schema.Kind switch
        {
            ContractKind.Calculation => (Implementation is ICalculation, "a calculation", nameof(ICalculation)),
            ContractKind.Rule => (Implementation is IRule, "a rule", nameof(IRule)),
            ContractKind.CommandHandler => (Implementation is ICommandHandler, "a command handler", nameof(ICommandHandler)),
            ContractKind.EventHandler => (Implementation is IEventSubscriber, "an event handler", nameof(IEventSubscriber)),
            ContractKind.ApproverResolver => (Implementation is IApproverResolver, "an approver resolver", nameof(IApproverResolver)),
            ContractKind.RowFilter => (Implementation is IRowFilter, "a row filter", nameof(IRowFilter)),
            _ => throw new ArgumentOutOfRangeException(nameof(Schema), Schema.Kind, null),
        };
        if (!fits)
            throw new ArgumentException(
                $"Contract '{Schema.QualifiedName}' is {kind}, but {Implementation.GetType().FullName} does not implement {contractInterface}.",
                nameof(Implementation));
        this.Schema = Schema;
        this.Implementation = Implementation;
    }

    public ContractSchema Schema { get; }
    public object Implementation { get; }
}
