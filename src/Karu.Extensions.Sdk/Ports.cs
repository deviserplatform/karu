using System.Globalization;
using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// What a command handler gets besides the record and the input: the request id of the root write and the clients of
/// the ports its contract declares in <c>uses</c>. The platform builds it per handler call. A handler that needs no
/// port keeps overriding the two-argument <see cref="CommandHandler.Handle(EntityRecord, EntityRecord)"/>.
/// </summary>
public sealed class HandlerContext
{
    readonly Func<string, IPortClient>? _resolver;

    /// <param name="requestId">The request id of the root write; null when there is none (tests).</param>
    /// <param name="port">Finds the client of a port by the name as the handler wrote it. It throws for a name the
    /// handler may not use; the platform's resolver names the declared ports.</param>
    public HandlerContext(string? requestId, Func<string, IPortClient> port, HandlerServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(port);
        RequestId = requestId;
        Services = services;
        _resolver = port;
    }

    HandlerContext() { }

    /// <summary>A context with no request id and no ports: <see cref="Port"/> throws
    /// <see cref="InvalidOperationException"/> saying that no ports are declared.</summary>
    public static HandlerContext None { get; } = new();

    /// <summary>The request id shared by every handler run of one root write; null in <see cref="None"/>.</summary>
    public string? RequestId { get; }
    public HandlerServices? Services { get; }
    public IHandlerData Data => Services?.Data ?? throw new InvalidOperationException("No transaction data capabilities were supplied.");
    public string? User => Services?.User;
    public DateTime UtcNow => Services?.UtcNow ?? throw new InvalidOperationException("No transaction clock was supplied.");

    /// <summary>The client of a port the handler's contract declares in <c>uses</c>, by the name written there or by
    /// its qualified name (<c>Customers.TaxRegistry</c>).</summary>
    /// <exception cref="InvalidOperationException">The context declares no ports, or the resolver returned null.</exception>
    public IPortClient Port(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (_resolver is null)
            throw new InvalidOperationException($"Port '{name}' cannot be used: this handler call declares no ports (add the port to the contract's uses).");
        return _resolver(name) ?? throw new InvalidOperationException($"No client was supplied for port '{name}'.");
    }
}

/// <summary>The client of one port: calls an operation by name with input values by field name.</summary>
public interface IPortClient
{
    /// <summary>The port's qualified name, e.g. <c>Customers.TaxRegistry</c>.</summary>
    string Port { get; }

    /// <summary>Calls the operation; unset input fields are null. Throws <see cref="PortException"/> when the call
    /// fails or times out, and for a misuse (unknown operation or field, wrong type) the platform's usage exception.</summary>
    PortValues Call(string operation, IReadOnlyDictionary<string, object?> input);
}

/// <summary>
/// The input or output values of one port operation, read by field name and type like an <see cref="EntityRecord"/>
/// (same exceptions: <see cref="UnknownFieldException"/> with did-you-mean, <see cref="FieldTypeException"/>). Fields are
/// string, int, decimal (exact), bool, date, datetime (UTC) and value fields (read as <see cref="ValueRecord"/>); every
/// field is nullable. JSON property names are the field names, formats as in <see cref="WireFormat"/>.
/// </summary>
public sealed class PortValues
{
    readonly EntityRecord _record;

    PortValues(EntityRecord record, string port, string operation)
    {
        _record = record;
        Port = port;
        Operation = operation;
    }

    /// <summary>The port's qualified name, e.g. <c>Customers.TaxRegistry</c>.</summary>
    public string Port { get; }

    /// <summary>The operation name, e.g. <c>Verify</c>.</summary>
    public string Operation { get; }

    /// <summary>The fields in declaration order.</summary>
    public IReadOnlyList<string> Names => _record.Schema.Fields.Select(f => f.Name).ToArray();

    /// <summary>The id-less schema these values follow (named like <c>Customers.TaxRegistry.Verify.input</c>).</summary>
    public EntitySchema Schema => _record.Schema;

    /// <summary>The value of a field in its CLR type (string, int, decimal, bool, <see cref="DateOnly"/>,
    /// <see cref="DateTime"/> UTC, <see cref="ValueRecord"/>), or null.</summary>
    /// <exception cref="UnknownFieldException">No such field.</exception>
    public object? this[string name] => Read(name);

    /// <summary>Reads a field as <typeparamref name="T"/> (see <see cref="EntityRecord.Get{T}"/>).</summary>
    public T Get<T>(string name) => _record.Get<T>(name);

    /// <summary>Reads a value field as its parts; null when it has no value.</summary>
    public ValueRecord? GetValue(string name) => _record.GetValueObject(name);

    /// <summary>True when the field's value is null.</summary>
    public bool IsNull(string name) => _record.IsNull(name);

    /// <summary>The values as CLR values keyed by field name in declaration order (what <see cref="FromInput"/> accepts).</summary>
    public IReadOnlyDictionary<string, object?> ToDictionary()
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in _record.Schema.Fields) result[f.Name] = Read(f.Name);
        return result;
    }

    /// <summary>The values as a wire-format JSON object, one property per field in declaration order.</summary>
    public JsonElement ToJson() => _record.ToJson();

    /// <summary>Writes the values as <see cref="ToJson"/> does.</summary>
    public void WriteTo(Utf8JsonWriter writer) => _record.WriteTo(writer);

    /// <summary>Builds values from wire-format JSON by the declared fields (<paramref name="fields"/> is the id-less
    /// schema <c>&lt;Port&gt;.&lt;Operation&gt;.input</c> or <c>.output</c>). Missing properties are null.</summary>
    /// <exception cref="WireFormatException">Not an object, a wrong JSON kind or a malformed value.</exception>
    /// <exception cref="UnknownFieldException">A property that is not a declared field (did-you-mean).</exception>
    /// <exception cref="ArgumentException">A schema with an id field.</exception>
    public static PortValues FromJson(EntitySchema fields, JsonElement json)
    {
        Check(fields);
        var (port, operation) = Split(fields.QualifiedName);
        return new(EntityRecord.FromJson(fields, json), port, operation);
    }

    /// <summary>Builds values from CLR values keyed by field name; unset fields are null. A value field takes a
    /// <see cref="ValueRecord"/> or a dictionary of its parts; decimals stay exact, a local datetime is converted to UTC.</summary>
    /// <exception cref="UnknownFieldException">A name that is not a declared field (did-you-mean).</exception>
    /// <exception cref="FieldTypeException">A value of the wrong type.</exception>
    /// <exception cref="ArgumentException">A schema with an id field.</exception>
    public static PortValues FromInput(EntitySchema fields, IReadOnlyDictionary<string, object?> values)
    {
        Check(fields);
        var (port, operation) = Split(fields.QualifiedName);
        return new(EntityRecord.Create(fields, values), port, operation);
    }

    public override string ToString() => _record.Schema.QualifiedName;

    object? Read(string name)
    {
        var field = _record.Schema.Find(name);
        if (field is null) return _record.Get<object>(name); // throws UnknownFieldException with did-you-mean
        return field.Kind switch
        {
            FieldKind.String or FieldKind.Enum => _record.Get<string?>(name),
            FieldKind.Int => _record.Get<int?>(name),
            FieldKind.Decimal => _record.Get<decimal?>(name),
            FieldKind.Bool => _record.Get<bool?>(name),
            FieldKind.Date => _record.Get<DateOnly?>(name),
            FieldKind.DateTime => _record.Get<DateTime?>(name),
            FieldKind.Value => _record.GetValueObject(name),
            FieldKind.Ref => _record.Ref(name),
            _ => _record.Get<long?>(name),
        };
    }

    static void Check(EntitySchema fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.IdField is not null)
            throw new ArgumentException($"'{fields.QualifiedName}' has an id field; port values have none.", nameof(fields));
    }

    /// <summary>"Customers.TaxRegistry.Verify.input" gives ("Customers.TaxRegistry", "Verify"); a name without the
    /// input/output suffix is split at its last dot.</summary>
    static (string Port, string Operation) Split(string name)
    {
        foreach (var suffix in new[] { ".input", ".output" })
            if (name.EndsWith(suffix, StringComparison.Ordinal)) { name = name[..^suffix.Length]; break; }
        var dot = name.LastIndexOf('.');
        return dot < 0 ? ("", name) : (name[..dot], name[(dot + 1)..]);
    }
}

/// <summary>Why a port call failed: it ran into the binding's timeout, or the adapter threw.</summary>
public enum PortFailureKind { TimedOut, AdapterFailed }

/// <summary>
/// A port call failed. <see cref="Exception.Message"/> is safe to show: <c>Customers.TaxRegistry.Verify timed out after
/// 5 s.</c> or <c>Customers.TaxRegistry.Verify failed.</c>. <see cref="Detail"/> holds the adapter's redacted text for
/// the platform's log; a handler should not show it to users.
/// </summary>
public sealed class PortException : Exception
{
    /// <param name="port">The port's qualified name.</param>
    /// <param name="operation">The operation name.</param>
    /// <param name="kind">Timed out or adapter failed.</param>
    /// <param name="timeout">The timeout that was exceeded; used in the message of a timeout (whole seconds print
    /// without decimals: <c>5 s</c>, <c>2.5 s</c>).</param>
    /// <param name="detail">The adapter's failure text, already redacted; null is empty.</param>
    public PortException(string port, string operation, PortFailureKind kind, TimeSpan? timeout = null, string? detail = null)
        : base(Format(port, operation, kind, timeout))
    {
        Port = port;
        Operation = operation;
        Kind = kind;
        Timeout = timeout;
        Detail = detail ?? "";
    }

    public string Port { get; }
    public string Operation { get; }
    public PortFailureKind Kind { get; }
    /// <summary>The exceeded timeout of a <see cref="PortFailureKind.TimedOut"/> failure, if given.</summary>
    public TimeSpan? Timeout { get; }
    /// <summary>The redacted adapter text (platform only); empty when there is none.</summary>
    public string Detail { get; }

    static string Format(string port, string operation, PortFailureKind kind, TimeSpan? timeout)
    {
        ArgumentException.ThrowIfNullOrEmpty(port);
        ArgumentException.ThrowIfNullOrEmpty(operation);
        var name = $"{port}.{operation}";
        return kind switch
        {
            PortFailureKind.TimedOut => timeout is { } t
                ? $"{name} timed out after {t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} s."
                : $"{name} timed out.",
            PortFailureKind.AdapterFailed => $"{name} failed.",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }
}

/// <summary>
/// Base class of a port adapter: the code that talks to the outside service. Declare each setting it reads with
/// <see cref="PortSettingAttribute"/>; implement each operation as a public method named like the operation, taking its
/// input type (a class or record whose properties match the input fields by PascalCase name) and a
/// <see cref="PortCallContext"/>, and returning a <c>Task</c> of its output type. The class needs a public
/// parameterless constructor.
/// </summary>
public abstract class PortAdapter { }

/// <summary>Declares a setting key the adapter reads from <see cref="PortCallContext.Settings"/>, e.g.
/// <c>[PortSetting("apiKey")]</c>. The binding must list it.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class PortSettingAttribute(string key) : Attribute
{
    public string Key { get; } = key;
}

/// <summary>What an adapter operation receives besides its input.</summary>
public sealed class PortCallContext
{
    /// <exception cref="ArgumentException">An empty port, operation, request id or idempotency key.</exception>
    public PortCallContext(string port, string operation, string requestId, string idempotencyKey, PortSettings settings,
        HttpClient http, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(port);
        ArgumentException.ThrowIfNullOrEmpty(operation);
        ArgumentException.ThrowIfNullOrEmpty(requestId);
        ArgumentException.ThrowIfNullOrEmpty(idempotencyKey);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(http);
        Port = port;
        Operation = operation;
        RequestId = requestId;
        IdempotencyKey = idempotencyKey;
        Settings = settings;
        Http = http;
        CancellationToken = cancellationToken;
    }

    /// <summary>The port's qualified name.</summary>
    public string Port { get; }
    public string Operation { get; }
    /// <summary>The request id of the root write.</summary>
    public string RequestId { get; }
    /// <summary>Unique per port call: <c>&lt;requestId&gt;-&lt;invocation&gt;-&lt;call&gt;</c>. Send it to the service so a
    /// retry of the same call is recognised; an adapter's own retry reuses it.</summary>
    public string IdempotencyKey { get; }
    /// <summary>The settings the adapter declared, resolved.</summary>
    public PortSettings Settings { get; }
    /// <summary>The HTTP client of the binding; its timeout is the binding's.</summary>
    public HttpClient Http { get; }
    /// <summary>Cancelled when the call outlasts the binding's timeout.</summary>
    public CancellationToken CancellationToken { get; }
}

/// <summary>The resolved setting values an adapter declared. <see cref="ToString"/> prints names only, never values.</summary>
public sealed class PortSettings
{
    readonly Dictionary<string, string> _values;

    public PortSettings(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = new Dictionary<string, string>(values, StringComparer.Ordinal);
        Keys = _values.Keys.Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>The declared keys, ordinally sorted.</summary>
    public IReadOnlyList<string> Keys { get; }

    /// <summary>The value of a declared key.</summary>
    /// <exception cref="KeyNotFoundException">An undeclared key: <c>Setting 'x' is not declared by the adapter. Declared
    /// settings: apiKey, baseUrl.</c></exception>
    public string this[string key] =>
        _values.TryGetValue(key, out var value)
            ? value
            : throw new KeyNotFoundException($"Setting '{key}' is not declared by the adapter. Declared settings: {(Keys.Count == 0 ? "none" : string.Join(", ", Keys))}.");

    public bool Contains(string key) => _values.ContainsKey(key);

    /// <summary>Names only: <c>PortSettings(apiKey, baseUrl)</c>.</summary>
    public override string ToString() => $"PortSettings({string.Join(", ", Keys)})";
}

/// <summary>A port as the invoker and gateway see it: qualified name and operations.</summary>
public sealed record PortSchema
{
    public PortSchema(string qualifiedName, IReadOnlyList<OperationSchema> operations)
    {
        ArgumentException.ThrowIfNullOrEmpty(qualifiedName);
        ArgumentNullException.ThrowIfNull(operations);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var op in operations)
        {
            ArgumentNullException.ThrowIfNull(op, nameof(operations));
            if (!seen.Add(op.Name))
                throw new ArgumentException($"Port '{qualifiedName}' lists operation '{op.Name}' twice.", nameof(operations));
        }
        QualifiedName = qualifiedName;
        Operations = operations.ToArray();
    }

    public string QualifiedName { get; init; }
    public IReadOnlyList<OperationSchema> Operations { get; init; }

    /// <summary>The operation with that exact name, or null.</summary>
    public OperationSchema? Find(string operation) => Operations.FirstOrDefault(o => o.Name == operation);
}

/// <summary>One operation: its name and id-less input and output schemas, named
/// <c>Customers.TaxRegistry.Verify.input</c> and <c>.output</c>.</summary>
public sealed record OperationSchema
{
    /// <exception cref="ArgumentException">An empty name, or an input or output schema with an id field.</exception>
    public OperationSchema(string name, EntitySchema input, EntitySchema output)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        if (input.IdField is not null) throw new ArgumentException($"'{input.QualifiedName}' has an id field; port values have none.", nameof(input));
        if (output.IdField is not null) throw new ArgumentException($"'{output.QualifiedName}' has an id field; port values have none.", nameof(output));
        Name = name;
        Input = input;
        Output = output;
    }

    public string Name { get; init; }
    public EntitySchema Input { get; init; }
    public EntitySchema Output { get; init; }
}
