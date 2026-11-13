using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Extensions.Testing;

/// <summary>
/// A fake of one port for handler tests (add-connector-ports design D13), made with <see cref="ExtensionTestHost.Fake"/>:
/// <code>
/// var registry = host.Fake("Customers.TaxRegistry")
///     .On("Verify", input => new() { ["valid"] = true, ["taxNumber"] = "DE123456789" });
/// var outcome = host.Handle("Customers.VerifyTaxNumber", customer, command, new Dictionary&lt;string, IPortClient&gt; { ["Customers.TaxRegistry"] = registry });
/// var call = Assert.Single(registry.Calls);   // call.Operation, call.Input.Get&lt;string&gt;("country")
/// </code>
/// The handler's input and the answer go through <see cref="PortValues"/> (<see cref="PortValues.FromInput"/>) as the
/// gateway's do, so a wrong type or an unknown name fails with the runtime's message.
/// </summary>
public sealed class FakePort : IPortClient
{
    readonly PortSchema _schema;
    readonly Dictionary<string, Func<PortValues, Dictionary<string, object?>>> _answers = new(StringComparer.Ordinal);
    readonly Dictionary<string, (PortFailureKind Kind, string? Detail)> _failures = new(StringComparer.Ordinal);
    readonly List<(string Operation, PortValues Input)> _calls = [];

    internal FakePort(PortDef port)
    {
        _schema = SchemaMap.Port(port);
    }

    /// <summary>The qualified name of the port, e.g. <c>Customers.TaxRegistry</c>.</summary>
    public string Port => _schema.QualifiedName;

    /// <summary>The calls made so far, in order, with their input as the port's operation sees it.</summary>
    public IReadOnlyList<(string Operation, PortValues Input)> Calls => _calls;

    /// <summary>Answers <paramref name="operation"/> with the values <paramref name="answer"/> returns for the call's
    /// input (output fields by name; unset ones are null). Replaces an earlier <see cref="On"/> or <see cref="Fails"/>.</summary>
    public FakePort On(string operation, Func<PortValues, Dictionary<string, object?>> answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        Operation(operation);
        _failures.Remove(operation);
        _answers[operation] = answer;
        return this;
    }

    /// <summary>Makes <paramref name="operation"/> throw the <see cref="PortException"/> of the runtime with this
    /// <paramref name="kind"/> (a timeout reports the default binding timeout, 5 s). <paramref name="detail"/> is the
    /// exception's <see cref="PortException.Detail"/>.</summary>
    public FakePort Fails(string operation, PortFailureKind kind, string? detail = null)
    {
        Operation(operation);
        _answers.Remove(operation);
        _failures[operation] = (kind, detail);
        return this;
    }

    public PortValues Call(string operation, IReadOnlyDictionary<string, object?> input)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(input);
        var schema = Operation(operation);
        var values = PortValues.FromInput(schema.Input, input);
        _calls.Add((operation, values));
        if (_failures.TryGetValue(operation, out var failure))
            throw new PortException(Port, operation, failure.Kind,
                failure.Kind == PortFailureKind.TimedOut ? PortBindingDef.DefaultTimeout : null, failure.Detail);
        if (!_answers.TryGetValue(operation, out var answer))
            throw new ExtensionTestException($"The fake of {Port} has no answer for '{operation}'; add On(\"{operation}\", ...) or Fails(\"{operation}\", ...).");
        var given = answer(values) ?? throw new ExtensionTestException($"The answer of the fake {Port}.{operation} is null; return the output values.");
        return PortValues.FromInput(schema.Output, given);
    }

    OperationSchema Operation(string operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return _schema.Find(operation) ?? throw new ExtensionTestException(
            $"Port {Port} has no operation '{operation}'. Operations: {string.Join(", ", _schema.Operations.Select(o => o.Name))}.");
    }
}

/// <summary>The client <see cref="ExtensionTestHost.Adapter"/> returns: calls run the adapter through the gateway.
/// Dispose it to release the adapter's HTTP client when it owns one.</summary>
public sealed class AdapterPortClient : IPortClient, IDisposable
{
    readonly PortGateway _gateway;
    readonly string _requestId;
    int _calls;

    internal AdapterPortClient(string port, PortGateway gateway, string requestId)
    {
        Port = port;
        _gateway = gateway;
        _requestId = requestId;
    }

    public string Port { get; }

    public PortValues Call(string operation, IReadOnlyDictionary<string, object?> input)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(input);
        return _gateway.Call(new PortCallRequest(Port, operation, input, _requestId, 1, ++_calls));
    }

    public void Dispose() => _gateway.Dispose();
}
