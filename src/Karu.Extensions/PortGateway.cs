using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Extensions;

/// <summary>A port call went against the declarations: an unknown port or operation, a value that does not fit the
/// declared input, an adapter whose input or output does not fit, or a call that is not allowed (a write made by an event
/// subscriber, no gateway). It is an extension failure, not a failure of the outside service.</summary>
public sealed class PortUsageException(string message) : Exception(message);

/// <summary>One port call: the qualified port, the operation, the input values by field name, the request id of the root
/// write, the handler run of that write (from 1) and the port call number inside that run (from 1).</summary>
public sealed record PortCallRequest(string Port, string Operation, IReadOnlyDictionary<string, object?> Input,
    string RequestId, int Invocation, int Call);

/// <summary>How a port call ended.</summary>
public enum PortCallOutcome { Succeeded, TimedOut, AdapterFailed, Misuse }

/// <summary>What the gateway reports about one call. Never values.</summary>
public sealed record PortCallLog(string Port, string Operation, string RequestId, TimeSpan Elapsed, PortCallOutcome Outcome);

/// <summary>
/// Runs port calls through the bound adapters (add-connector-ports design D8): converts the input through its declared
/// fields into the adapter's input type, runs the adapter inside <see cref="Task.Run(Func{Task})"/> bounded by the
/// binding's timeout, and converts the output back into <see cref="PortValues"/>. Owns one <see cref="HttpClient"/> per
/// binding and disposes them. <see cref="Call"/> blocks the calling thread.
/// </summary>
public sealed class PortGateway : IDisposable
{
    /// <summary>The longest adapter failure text kept.</summary>
    public const int MaxDetailLength = 1000;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    sealed record Entry(PortSchema Schema, BoundAdapter Adapter, TimeSpan Timeout, PortSettings Settings, HttpClient Http, bool OwnsHttp);

    readonly Dictionary<string, Entry> _ports = new(StringComparer.Ordinal);
    readonly Func<string, string> _redact;
    readonly Action<PortCallLog>? _log;
    bool _disposed;

    /// <param name="model">Declares the ports.</param>
    /// <param name="adapters">The bound adapters by qualified port.</param>
    /// <param name="connectors">The bindings; a port's timeout is its binding's (default when unbound).</param>
    /// <param name="settings">Resolved settings by qualified port; a port without an entry gets none. An adapter sees only
    /// the keys it declared.</param>
    /// <param name="redact">Applied to an adapter's failure text (group 10 passes the secret redactor).</param>
    /// <param name="log">Called after every call; exceptions from it are swallowed.</param>
    public PortGateway(AppModel model, IReadOnlyDictionary<string, BoundAdapter> adapters, ConnectorBindingDef connectors,
        IReadOnlyDictionary<string, PortSettings> settings, Func<string, string> redact, Action<PortCallLog>? log = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(adapters);
        ArgumentNullException.ThrowIfNull(connectors);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(redact);
        _redact = redact;
        _log = log;
        try
        {
            foreach (var (name, adapter) in adapters)
            {
                var port = model.FindPort(name)
                    ?? throw new ArgumentException($"Port '{name}' is bound to an adapter, but the model does not declare it.", nameof(adapters));
                var timeout = connectors.Find(name)?.Timeout ?? PortBindingDef.DefaultTimeout;
                Add(port, adapter, settings.GetValueOrDefault(name), timeout, null);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    PortGateway(PortDef port, BoundAdapter adapter, PortSettings? settings, TimeSpan timeout, HttpClient? http,
        Func<string, string>? redact, Action<PortCallLog>? log)
    {
        _redact = redact ?? (text => text);
        _log = log;
        Add(port, adapter, settings, timeout, http);
    }

    /// <summary>A gateway for one adapter, for the test host: <paramref name="port"/> is the declared port,
    /// <paramref name="settings"/> the values the adapter reads (only its declared keys are passed on), <paramref name="http"/>
    /// an external client the adapter gets instead of a gateway-owned one (not disposed, its timeout not touched).</summary>
    public static PortGateway ForAdapter(PortDef port, BoundAdapter adapter, PortSettings? settings, TimeSpan timeout,
        HttpClient? http = null, Func<string, string>? redact = null, Action<PortCallLog>? log = null)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentNullException.ThrowIfNull(adapter);
        return new PortGateway(port, adapter, settings, timeout, http, redact, log);
    }

    void Add(PortDef port, BoundAdapter adapter, PortSettings? settings, TimeSpan timeout, HttpClient? external)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        if (adapter.Port != port.QualifiedName)
            throw new ArgumentException($"The adapter is bound to port '{adapter.Port}', not '{port.QualifiedName}'.", nameof(adapter));
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be positive.");
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        if (settings is not null)
            foreach (var key in adapter.Settings)
                if (settings.Contains(key)) declared[key] = settings[key];
        var http = external ?? new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = timeout };
        _ports.Add(port.QualifiedName, new Entry(SchemaMap.Port(port), adapter, timeout, new PortSettings(declared), http, external is null));
    }

    /// <summary>The qualified names of the ports this gateway serves.</summary>
    public IReadOnlyCollection<string> Ports => _ports.Keys;

    /// <summary>Runs one call and returns the adapter's output.</summary>
    /// <exception cref="PortUsageException">Unknown port or operation, or values that do not fit.</exception>
    /// <exception cref="PortException">The adapter threw, returned nothing, or outlasted the timeout.</exception>
    public PortValues Call(PortCallRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_ports.TryGetValue(request.Port, out var entry))
            throw new PortUsageException($"Port '{request.Port}' is not bound to an adapter. Bound ports: {Names(_ports.Keys)}.");
        var operation = entry.Schema.Find(request.Operation)
            ?? throw new PortUsageException($"Port {request.Port} has no operation '{request.Operation}'. Operations: {Names(entry.Schema.Operations.Select(o => o.Name))}.");
        var watch = Stopwatch.StartNew();
        var outcome = PortCallOutcome.Misuse;
        try
        {
            var result = Run(entry, operation, request, watch, out outcome);
            outcome = PortCallOutcome.Succeeded;
            return result;
        }
        catch (PortException e)
        {
            outcome = e.Kind == PortFailureKind.TimedOut ? PortCallOutcome.TimedOut : PortCallOutcome.AdapterFailed;
            throw;
        }
        finally
        {
            if (_log is not null)
            {
                try { _log(new PortCallLog(request.Port, request.Operation, request.RequestId, watch.Elapsed, outcome)); }
                catch { /* a logging problem never fails a write */ }
            }
        }
    }

    PortValues Run(Entry entry, OperationSchema operation, PortCallRequest request, Stopwatch watch, out PortCallOutcome outcome)
    {
        outcome = PortCallOutcome.Misuse;
        var name = $"{request.Port}.{request.Operation}";
        var bound = entry.Adapter.Operations.GetValueOrDefault(request.Operation)
            ?? throw new PortUsageException($"The adapter of {request.Port} has no method for operation '{request.Operation}'.");
        var input = ConvertInput(operation, bound, request, name);
        var context = new Func<CancellationToken, PortCallContext>(token => new PortCallContext(request.Port, request.Operation,
            request.RequestId, $"{request.RequestId}-{request.Invocation}-{request.Call}", entry.Settings, entry.Http, token));

        // Disposed only once the adapter's task has finished: on a busy machine the adapter can start after the call has
        // timed out, and it must then get the cancelled token rather than fail reading a disposed source.
        var cts = new CancellationTokenSource();
        var cancelToken = cts.Token;
        var clock = Stopwatch.StartNew();
        // When the adapter's task finished, measured from the start of the timeout (ticks of a TimeSpan).
        long finishedTicks = 0;
        // Task.Run so an adapter that blocks before its first await still times out.
        var run = Task.Run(async () =>
        {
            try { return await Invoke(entry.Adapter.Instance, bound.Method, input, context(cancelToken)).ConfigureAwait(false); }
            finally { Interlocked.Exchange(ref finishedTicks, clock.Elapsed.Ticks); }
        }, CancellationToken.None);
        // A timed wait on this thread, not a Task.Delay: the delay completes through a thread-pool timer callback, which
        // a saturated pool runs late, so the call would overrun its timeout.
        Task.WaitAny([run], entry.Timeout);
        // On a busy machine this thread can wake long after both tasks completed, so the adapter's own finishing time
        // decides: a result or failure that came after the timeout is ignored and the call timed out.
        if (!run.IsCompleted || TimeSpan.FromTicks(Interlocked.Read(ref finishedTicks)) >= entry.Timeout)
        {
            cts.Cancel();
            _ = run.ContinueWith(t => { _ = t.Exception; cts.Dispose(); }, TaskScheduler.Default); // observed, never rethrown
            throw new PortException(request.Port, request.Operation, PortFailureKind.TimedOut, entry.Timeout);
        }
        cts.Dispose();
        (bool Has, object? Value) answer;
        try { answer = run.GetAwaiter().GetResult(); }
        catch (Exception e)
        {
            throw Failed(request, $"{e.GetType().Name}: {e.Message}");
        }
        if (!answer.Has || answer.Value is null)
            throw Failed(request, answer.Has ? "The adapter returned no result." : "The adapter returned no task.");
        return ConvertOutput(operation, bound, answer.Value, name);
    }

    static async Task<(bool Has, object? Value)> Invoke(PortAdapter adapter, MethodInfo method, object input, PortCallContext context)
    {
        Task? task;
        try { task = (Task?)method.Invoke(adapter, [input, context]); }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
        if (task is null) return (false, null);
        await task.ConfigureAwait(false);
        return (true, task.GetType().GetProperty("Result")?.GetValue(task));
    }

    PortException Failed(PortCallRequest request, string text)
    {
        var detail = _redact(text);
        if (detail.Length > MaxDetailLength) detail = detail[..MaxDetailLength];
        return new PortException(request.Port, request.Operation, PortFailureKind.AdapterFailed, null, detail);
    }

    static object ConvertInput(OperationSchema operation, AdapterOperation bound, PortCallRequest request, string name)
    {
        ArgumentNullException.ThrowIfNull(request.Input);
        JsonElement json;
        try { json = PortValues.FromInput(operation.Input, request.Input).ToJson(); }
        catch (Exception e) when (e is UnknownFieldException or FieldTypeException or WireFormatException or ArgumentException)
        {
            throw new PortUsageException($"{name}: the input does not fit '{operation.Input.QualifiedName}': {e.Message}");
        }
        try
        {
            return json.Deserialize(bound.Input, Json)
                ?? throw new PortUsageException($"{name}: the input became null for the adapter's {bound.Input.Name}.");
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new PortUsageException($"{name}: the declared input does not fit the adapter's {bound.Input.Name}: {e.Message}");
        }
    }

    static PortValues ConvertOutput(OperationSchema operation, AdapterOperation bound, object output, string name)
    {
        try { return PortValues.FromJson(operation.Output, JsonSerializer.SerializeToElement(output, bound.Output, Json)); }
        catch (Exception e) when (e is UnknownFieldException or WireFormatException or ArgumentException or JsonException or NotSupportedException)
        {
            throw new PortUsageException($"{name}: the adapter's {bound.Output.Name} does not fit '{operation.Output.QualifiedName}': {e.Message}");
        }
    }

    static string Names(IEnumerable<string> names)
    {
        var list = names.Order(StringComparer.Ordinal).ToArray();
        return list.Length == 0 ? "none" : string.Join(", ", list);
    }

    /// <summary>Disposes the HTTP clients the gateway created.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var entry in _ports.Values)
            if (entry.OwnsHttp) entry.Http.Dispose();
    }
}
