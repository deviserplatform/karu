using System.Text.Json;
using System.Text.Json.Serialization;
using Karu.Sdk;

namespace Karu.Runtime;

/// <summary>
/// The one entry point to extension code (ADR-0005). Input and output are JSON, so an implementation may run
/// the extension in-process or in another process without changing contracts or extension code.
/// </summary>
public interface IExtensionInvoker
{
    Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default);
}

/// <summary>JSON-serialisable outcome of one contract call. Calculations set Value; rules set Valid and Errors.</summary>
public sealed record InvocationResult
{
    public required string Contract { get; init; }
    public required string Kind { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JsonElement? Value { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Valid { get; init; }
    public IReadOnlyList<FieldError> Errors { get; init; } = [];

    public T? ValueAs<T>() => Value is { } v ? v.Deserialize<T>(Json.Options) : default;
}

public sealed class ExtensionInvocationException(string contract, string message, Exception? inner = null)
    : Exception($"Contract '{contract}' failed: {message}", inner)
{
    public string Contract { get; } = contract;
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

public sealed class InProcessInvoker(AppModel model, ExtensionSet extensions) : IExtensionInvoker
{
    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        if (!model.Contracts.TryGetValue(contract, out var spec))
            throw new KeyNotFoundException($"The model declares no contract '{contract}'.");
        var schema = model.Entity(spec.Input);
        var record = Record.FromJson(input, schema, model.Entity);
        var extension = extensions.Get(contract);
        try
        {
            return Task.FromResult(extension switch
            {
                ICalculation calc => new InvocationResult
                {
                    Contract = contract,
                    Kind = "calculation",
                    Value = JsonSerializer.SerializeToElement(calc.Invoke(record), calc.OutputType, Json.Options),
                },
                IRule rule => FromRule(contract, schema, rule.Invoke(record)),
                _ => throw new InvalidOperationException($"Unsupported extension type {extension.GetType()}"),
            });
        }
        catch (Exception e) when (e is not ExtensionInvocationException)
        {
            throw new ExtensionInvocationException(contract, e.Message, e);
        }
    }

    static InvocationResult FromRule(string contract, EntitySchema schema, RuleResult result)
    {
        // Field errors must name a member of the input entity (or null for entity-level), so the UI can place them.
        foreach (var e in result.Errors.Where(e => e.Field is not null && !schema.HasMember(e.Field)))
            throw new ExtensionInvocationException(contract, $"rule returned an error for '{e.Field}', which is not a member of {schema.Name}.");
        return new InvocationResult { Contract = contract, Kind = "rule", Valid = result.Valid, Errors = result.Errors };
    }
}
