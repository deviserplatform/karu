using Karu.Extensions.Sdk;

namespace Karu.Extensions;

/// <summary>A contract bound to its implementation instance (design D7): an <see cref="ICalculation"/> for a
/// calculation, an <see cref="IRule"/> for a rule. The constructor throws on a mismatch.</summary>
public sealed record BoundContract
{
    public BoundContract(ContractSchema Schema, object Implementation)
    {
        ArgumentNullException.ThrowIfNull(Schema);
        ArgumentNullException.ThrowIfNull(Implementation);
        var fits = Schema.Kind == ContractKind.Calculation ? Implementation is ICalculation : Implementation is IRule;
        if (!fits)
            throw new ArgumentException(
                $"Contract '{Schema.QualifiedName}' is a {(Schema.Kind == ContractKind.Calculation ? "calculation" : "rule")}, " +
                $"but {Implementation.GetType().FullName} does not implement {(Schema.Kind == ContractKind.Calculation ? nameof(ICalculation) : nameof(IRule))}.",
                nameof(Implementation));
        this.Schema = Schema;
        this.Implementation = Implementation;
    }

    public ContractSchema Schema { get; }
    public object Implementation { get; }
}
