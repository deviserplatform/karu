using System.Text;
using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// The one entry point to extension code (ADR-0005). The input is a wire-format record (<see cref="EntityRecord.ToJson"/>)
/// and the result is JSON-serialisable, so an in-process host can later be swapped for an out-of-process one.
/// Implementations never throw for extension problems: those come back as <see cref="InvocationResult.Failure"/>.
/// </summary>
public interface IExtensionInvoker
{
    Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default);
}

/// <summary>
/// The outcome of one contract call. Exactly one of <see cref="Value"/> (a calculation's value; JSON null when it
/// returned null), <see cref="Valid"/> (a rule's outcome, with <see cref="Errors"/>) and <see cref="Failure"/> is set.
/// JSON: <c>{"contract":"Catalogue.IsPremium","kind":"calculation","value":true}</c>,
/// <c>{"contract":"…","kind":"rule","valid":false,"errors":[{"field":"warrantyMonths","message":"…"}]}</c>,
/// <c>{"contract":"…","kind":"calculation","failure":"Contract '…' failed: boom"}</c>. <c>kind</c> is left out of a
/// failure for a contract the invoker does not know.
/// </summary>
public sealed class InvocationResult
{
    InvocationResult(string contract, ContractKind? kind, JsonElement? value, bool? valid, IReadOnlyList<RuleError> errors, string? failure)
    {
        ArgumentException.ThrowIfNullOrEmpty(contract);
        Contract = contract;
        Kind = kind;
        Value = value;
        Valid = valid;
        Errors = errors;
        Failure = failure;
    }

    /// <summary>A calculation's value as wire-format JSON (a JSON null element for a null result).</summary>
    public static InvocationResult ForValue(string contract, JsonElement value) =>
        new(contract, ContractKind.Calculation, value.Clone(), null, [], null);

    /// <summary>A rule's outcome: valid when there are no errors.</summary>
    public static InvocationResult ForOutcome(string contract, IReadOnlyList<RuleError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Any(e => e is null)) throw new ArgumentNullException(nameof(errors));
        return new(contract, ContractKind.Rule, null, errors.Count == 0, errors.ToArray(), null);
    }

    /// <summary>A failure; <paramref name="kind"/> is null when the contract is not known.</summary>
    public static InvocationResult ForFailure(string contract, ContractKind? kind, string failure)
    {
        ArgumentException.ThrowIfNullOrEmpty(failure);
        return new(contract, kind, null, null, [], failure);
    }

    /// <summary>The contract's qualified name, e.g. <c>Catalogue.IsPremium</c>.</summary>
    public string Contract { get; }
    /// <summary>The contract's kind; null only for a failure on a contract the invoker does not know.</summary>
    public ContractKind? Kind { get; }
    /// <summary>A calculation's value as wire-format JSON; null when this is not a calculation value.</summary>
    public JsonElement? Value { get; }
    /// <summary>A rule's outcome; null when this is not a rule outcome.</summary>
    public bool? Valid { get; }
    /// <summary>A rule's errors in rule order; empty otherwise.</summary>
    public IReadOnlyList<RuleError> Errors { get; }
    /// <summary>The failure text; null on success.</summary>
    public string? Failure { get; }

    /// <summary>The result as compact JSON. Writing, reading back with <see cref="FromJson(string)"/> and writing again
    /// gives the same text.</summary>
    public string ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        writer.WriteString("contract", Contract);
        if (Kind is { } kind) writer.WriteString("kind", KindName(kind));
        if (Value is { } value)
        {
            writer.WritePropertyName("value");
            value.WriteTo(writer);
        }
        if (Valid is { } valid)
        {
            writer.WriteBoolean("valid", valid);
            writer.WriteStartArray("errors");
            foreach (var e in Errors)
            {
                writer.WriteStartObject();
                if (e.Field is null) writer.WriteNull("field");
                else writer.WriteString("field", e.Field);
                writer.WriteString("message", e.Message);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        if (Failure is not null) writer.WriteString("failure", Failure);
        writer.WriteEndObject();
    }

    public static InvocationResult FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json);
            return FromJson(doc.RootElement);
        }
        catch (JsonException e)
        {
            throw new WireFormatException($"an invocation result is not valid JSON: {e.Message}");
        }
    }

    /// <summary>Reads a result strictly: unknown properties, a wrong JSON kind, or not exactly one of value, valid and
    /// failure throw <see cref="WireFormatException"/>.</summary>
    public static InvocationResult FromJson(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad($"must be a JSON object, not {json.ValueKind}");
        string? contract = null, failure = null;
        ContractKind? kind = null;
        JsonElement? value = null;
        bool? valid = null;
        List<RuleError>? errors = null;
        foreach (var p in json.EnumerateObject())
        {
            switch (p.Name)
            {
                case "contract": contract = Str(p); break;
                case "kind":
                    kind = Str(p) switch
                    {
                        "calculation" => ContractKind.Calculation,
                        "rule" => ContractKind.Rule,
                        var other => throw Bad($"has kind '{other}'; kind is calculation or rule"),
                    };
                    break;
                case "value": value = p.Value.Clone(); break;
                case "valid":
                    valid = p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.Value.GetBoolean() : throw Bad("has a valid that is not a boolean");
                    break;
                case "errors": errors = ReadErrors(p.Value); break;
                case "failure": failure = Str(p); break;
                default: throw Bad($"has the unknown property '{p.Name}'");
            }
        }
        if (string.IsNullOrEmpty(contract)) throw Bad("has no contract");
        if ((value is null ? 0 : 1) + (valid is null ? 0 : 1) + (failure is null ? 0 : 1) != 1)
            throw Bad("holds exactly one of value, valid and failure");
        if (failure is not null)
        {
            if (errors is not null) throw Bad("has errors on a failure");
            return ForFailure(contract, kind, failure);
        }
        if (value is not null)
        {
            if (kind != ContractKind.Calculation) throw Bad("has a value, so its kind is calculation");
            if (errors is not null) throw Bad("has errors on a calculation value");
            return ForValue(contract, value.Value);
        }
        if (kind != ContractKind.Rule) throw Bad("has valid, so its kind is rule");
        if (errors is null) throw Bad("has valid but no errors list");
        if (valid != (errors.Count == 0)) throw Bad("is valid exactly when its errors list is empty");
        return ForOutcome(contract, errors);
    }

    static string Str(JsonProperty p) =>
        p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : throw Bad($"has a {p.Name} that is not a string");

    static List<RuleError> ReadErrors(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Array) throw Bad("has errors that are not an array");
        var list = new List<RuleError>();
        foreach (var item in json.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw Bad("has an error that is not an object");
            string? field = null, message = null;
            foreach (var p in item.EnumerateObject())
            {
                if (p.Name == "field") field = p.Value.ValueKind == JsonValueKind.Null ? null : Str(p);
                else if (p.Name == "message") message = Str(p);
                else throw Bad($"has an error with the unknown property '{p.Name}'");
            }
            if (string.IsNullOrEmpty(message)) throw Bad("has an error without a message");
            if (field is "") throw Bad("has an error with an empty field");
            list.Add(new RuleError(field, message));
        }
        return list;
    }

    static string KindName(ContractKind kind) => kind == ContractKind.Calculation ? "calculation" : "rule";

    static WireFormatException Bad(string what) => new($"an invocation result {what}");

    public override string ToString() => ToJson();
}
