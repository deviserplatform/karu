using System.Text.Json;
using Karu.Extensions.Sdk;

namespace Karu.Extensions;

/// <summary>
/// Runs bound contracts in this process (design D7). <see cref="InvokeAsync"/> never throws for extension problems and
/// always returns a completed task, so engines may call it synchronously with <c>.GetAwaiter().GetResult()</c>:
/// <list type="bullet">
/// <item>the input is parsed strictly with <see cref="EntityRecord.FromJson"/> (flagged for calculations), before any
/// extension code runs;</item>
/// <item>a calculation's value is written with <see cref="WireFormat.Write"/> for the contract's output kind;</item>
/// <item>a rule error on a field the input entity lacks, any exception, and an unknown contract become
/// <see cref="InvocationResult.Failure"/>.</item>
/// </list>
/// </summary>
public sealed class InProcessInvoker : IExtensionInvoker
{
    readonly Dictionary<string, BoundContract> _contracts = new(StringComparer.Ordinal);

    public InProcessInvoker(IEnumerable<BoundContract> contracts)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        foreach (var bound in contracts)
        {
            ArgumentNullException.ThrowIfNull(bound, nameof(contracts));
            if (!_contracts.TryAdd(bound.Schema.QualifiedName, bound))
                throw new ArgumentException($"Contract '{bound.Schema.QualifiedName}' is bound twice.", nameof(contracts));
        }
    }

    /// <summary>The qualified names of the bound contracts.</summary>
    public IReadOnlyCollection<string> Contracts => _contracts.Keys;

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (ct.IsCancellationRequested) return Task.FromCanceled<InvocationResult>(ct);
        return Task.FromResult(Invoke(contract, input));
    }

    InvocationResult Invoke(string contract, JsonElement input)
    {
        if (!_contracts.TryGetValue(contract, out var bound))
            return InvocationResult.ForFailure(contract, null, UnknownContract(contract));
        var schema = bound.Schema;
        try
        {
            var record = EntityRecord.FromJson(schema.Input, input, forCalculation: schema.Kind == ContractKind.Calculation);
            return schema.Kind == ContractKind.Calculation
                ? Calculate(schema, (ICalculation)bound.Implementation, record)
                : Check(schema, (IRule)bound.Implementation, record);
        }
        catch (Exception e)
        {
            return InvocationResult.ForFailure(contract, schema.Kind, Failed(contract, e.Message));
        }
    }

    static InvocationResult Calculate(ContractSchema schema, ICalculation calculation, EntityRecord record)
    {
        var value = calculation.Calculate(record);
        var output = schema.Output!.Value;
        if (!WireFormat.TryConvert(output, value, out _))
            return InvocationResult.ForFailure(schema.QualifiedName, schema.Kind, Failed(schema.QualifiedName,
                $"the calculation returned {value!.GetType().Name}, but the contract's output is {WireFormat.TypeName(output)}."));
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) WireFormat.Write(writer, output, value);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return InvocationResult.ForValue(schema.QualifiedName, doc.RootElement);
    }

    static InvocationResult Check(ContractSchema schema, IRule rule, EntityRecord record)
    {
        var result = rule.Check(record);
        if (result is null)
            return InvocationResult.ForFailure(schema.QualifiedName, schema.Kind, Failed(schema.QualifiedName, "the rule returned no result."));
        foreach (var error in result.Errors)
            if (error.Field is { } field && !schema.Input.HasField(field))
                return InvocationResult.ForFailure(schema.QualifiedName, schema.Kind, Failed(schema.QualifiedName,
                    $"the rule reported an error on '{field}', which '{schema.Input.QualifiedName}' does not have."));
        return InvocationResult.ForOutcome(schema.QualifiedName, result.Errors);
    }

    /// <summary><c>Contract 'X' failed: &lt;message&gt;</c>.</summary>
    public static string Failed(string contract, string message) => $"Contract '{contract}' failed: {message}";

    /// <summary><c>Contract 'X' is not bound in this invoker.</c></summary>
    public static string UnknownContract(string contract) => $"Contract '{contract}' is not bound in this invoker.";
}
