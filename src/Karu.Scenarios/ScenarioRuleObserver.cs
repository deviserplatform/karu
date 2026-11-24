using System.Text.Json;
using Karu.Data.Records;
using Karu.Extensions.Sdk;

namespace Karu.Scenarios;

/// <summary>Step-local rule provenance without changing the SDK, API or save pipeline.</summary>
public sealed class ScenarioRuleObserver(IExtensionInvoker inner, Karu.Metamodel.AppModel? model = null) : IExtensionInvoker, IDisposable
{
    readonly List<InvocationResult> outcomes = [];
    public bool Faulted { get; private set; }
    public void Reset() { outcomes.Clear(); Faulted = false; }

    public async Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        try
        {
            var result = await inner.InvokeAsync(contract, input, ct).ConfigureAwait(false);
            if (result.Failure != null) Faulted = true;
            if (result.Kind == ContractKind.Rule && result.Valid == false) outcomes.Add(result);
            return result;
        }
        catch { Faulted = true; throw; }
    }

    public async Task<InvocationResult> InvokeHandlerAsync(string contract, JsonElement input, HandlerServices services, CancellationToken ct = default)
    {
        try
        {
            var result = await inner.InvokeHandlerAsync(contract, input, services, ct).ConfigureAwait(false);
            if (result.Failure is not null) Faulted = true;
            return result;
        }
        catch { Faulted = true; throw; }
    }

    public IReadOnlyList<string> Correlate(IReadOnlyList<FieldError> errors)
    {
        if (Faulted) return [];
        var remaining = errors.Where(e => e.Code == "rule").ToList();
        var names = new List<string>();
        foreach (var outcome in outcomes)
        {
            var available = remaining.ToList();
            var matched = true;
            foreach (var error in outcome.Errors)
            {
                var index = available.FindIndex(e => e.Message == error.Message &&
                    FieldMatches(outcome.Contract, e.Field, error.Field));
                if (index < 0) { matched = false; break; }
                available.RemoveAt(index);
            }
            if (!matched || outcome.Errors.Count == 0) continue;
            remaining = available;
            if (!names.Contains(outcome.Contract, StringComparer.Ordinal)) names.Add(outcome.Contract);
        }
        return names.AsReadOnly();
    }

    bool FieldMatches(string contract, string? actual, string? expected)
    {
        var input = model?.FindContract(contract)?.Input;
        var owner = input == null ? null : model!.FindEntity(input)?.Owner;
        if (owner == null) return actual == expected;
        var prefix = owner.Collection + "[";
        if (actual == null || !actual.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var end = actual.IndexOf(']', prefix.Length);
        if (end <= prefix.Length || !actual[prefix.Length..end].All(char.IsAsciiDigit)) return false;
        return actual[(end + 1)..] == (expected == null ? "" : "." + expected);
    }

    public void Dispose() { if (inner is IDisposable disposable) disposable.Dispose(); }
}
