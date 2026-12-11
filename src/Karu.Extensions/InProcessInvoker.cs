using System.Text.Json;
using Karu.Extensions.Sdk;

namespace Karu.Extensions;

/// <summary>
/// Runs bound contracts in this process (add-extension-sdk design D7, add-handlers-and-events design D6).
/// <see cref="InvokeAsync"/> never throws for extension problems and always returns a completed task, so engines may call
/// it synchronously with <c>.GetAwaiter().GetResult()</c>:
/// <list type="bullet">
/// <item>the input is parsed strictly before any extension code runs: a record with <see cref="EntityRecord.FromJson"/>
/// (flagged for calculations), a handler input with <see cref="HandlerInput.FromJson"/> (for one of the contract's
/// commands), an event with <see cref="EventRecord.FromJson"/> (the contract's event), a row filter's context with
/// <see cref="RowFilterInput.FromJson"/> (its contract and entity); a row filter's condition is written in the explicit
/// form (<see cref="Condition.ToJson"/>), null meaning no restriction;</item>
/// <item>a calculation's value is written with <see cref="WireFormat.Write"/> for the contract's output kind;</item>
/// <item>a handler's changes and a subscriber's writes are checked against their schemas and written as effect values
/// (<see cref="WireFormat.TryEffectJson(FieldSchema, object?, out JsonElement)"/>, references as ids, a value field as its
/// whole nested object), write names qualified;</item>
/// <item>an error on a field the input entity lacks, a bad change or write, any exception, and an unknown contract
/// become <see cref="InvocationResult.Failure"/>.</item>
/// </list>
/// </summary>
public sealed class InProcessInvoker : IExtensionInvoker
{
    readonly Dictionary<string, BoundContract> _contracts = new(StringComparer.Ordinal);
    readonly PortGateway? _ports;

    /// <param name="contracts">The bound contracts.</param>
    /// <param name="ports">Runs the port calls of command handlers; without it a handler's port clients fail on use
    /// (add-connector-ports design D9).</param>
    public InProcessInvoker(IEnumerable<BoundContract> contracts, PortGateway? ports = null)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        _ports = ports;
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

    public Task<InvocationResult> InvokeHandlerAsync(string contract, JsonElement input, HandlerServices services, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<InvocationResult>(ct);
        return Task.FromResult(Invoke(contract, input, services));
    }

    InvocationResult Invoke(string contract, JsonElement input, HandlerServices? services = null)
    {
        if (!_contracts.TryGetValue(contract, out var bound))
            return InvocationResult.ForFailure(contract, null, UnknownContract(contract));
        var schema = bound.Schema;
        try
        {
            return schema.Kind switch
            {
                ContractKind.Calculation => Calculate(schema, (ICalculation)bound.Implementation,
                    EntityRecord.FromJson(schema.Input, input, forCalculation: true)),
                ContractKind.Rule => Check(schema, (IRule)bound.Implementation, EntityRecord.FromJson(schema.Input, input)),
                ContractKind.CommandHandler => Handle(schema, (ICommandHandler)bound.Implementation, input, _ports, services),
                ContractKind.EventHandler => Dispatch(schema, (IEventSubscriber)bound.Implementation, input),
                ContractKind.ApproverResolver => InvocationResult.ForApprovers(contract,
                    ((IApproverResolver)bound.Implementation).Resolve(EntityRecord.FromJson(schema.Input, input))),
                ContractKind.RowFilter => Filter(schema, (IRowFilter)bound.Implementation, input),
                _ => throw new ArgumentOutOfRangeException(nameof(contract), schema.Kind, null),
            };
        }
        catch (HandlerDataException e) when (schema.Kind == ContractKind.CommandHandler)
        {
            return InvocationResult.ForHandler(contract, [new RuleError(null, e.Message)], []);
        }
        catch (PortException e)
        {
            return InvocationResult.ForPortFailure(contract, schema.Kind, Failed(contract, $"{e.Message} {e.Detail}".Trim()), e.Port);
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
            if (error.Field is { } field && !schema.Input.HasFieldPath(field))
                return InvocationResult.ForFailure(schema.QualifiedName, schema.Kind, Failed(schema.QualifiedName,
                    $"the rule reported an error on '{field}', which '{schema.Input.QualifiedName}' does not have."));
        return InvocationResult.ForOutcome(schema.QualifiedName, result.Errors);
    }

    static InvocationResult Handle(ContractSchema schema, ICommandHandler handler, JsonElement input, PortGateway? ports, HandlerServices? services)
    {
        var command = HandlerInput.ReadCommand(input);
        if (!schema.Commands.TryGetValue(command, out var inputSchema))
            return InvocationResult.ForFailure(schema.QualifiedName, schema.Kind,
                $"Contract '{schema.QualifiedName}' was called for command '{command}', which does not name it as its handler.");
        var call = HandlerInput.FromJson(input, schema.Input, inputSchema);
        var result = handler.Handle(call.Record, call.Input, Context(schema, call, ports, services));
        if (result is null) return Failure(schema, "the handler returned no result.");
        var entity = schema.Input;
        foreach (var error in result.Errors)
            if (error.Field is { } field && !entity.HasFieldPath(field))
                return Failure(schema, $"the handler reported an error on '{field}', which '{entity.QualifiedName}' does not have.");
        if (!result.Valid) return InvocationResult.ForHandler(schema.QualifiedName, result.Errors, []);
        var changes = new List<KeyValuePair<string, JsonElement>>(result.Changes.Count);
        foreach (var (name, value) in result.Changes)
        {
            var field = entity.Find(name);
            if (field is null)
                return Failure(schema, $"the handler changed '{name}', which '{entity.QualifiedName}' does not have.");
            if (field.Kind == FieldKind.Id) return Failure(schema, $"the handler changed '{name}', the record id.");
            if (field.IsComputed) return Failure(schema, $"the handler changed '{name}', which is computed.");
            if (!WireFormat.TryEffectJson(field, value, out var json))
                return Failure(schema, $"the handler set '{name}' to {A(value!.GetType().Name)}, but '{name}' is {Is(field)}.");
            changes.Add(new(name, json));
        }
        foreach (var (name, items) in result.CollectionChanges)
        {
            if (entity.FindCollection(name) is not { } child)
                return Failure(schema, entity.HasField(name)
                    ? $"the handler replaced '{name}' with SetChildren, but '{name}' is a field; use Set."
                    : $"the handler replaced the collection '{name}', which '{entity.QualifiedName}' does not have.");
            if (!ChildEffects.TryWrite(child, items, out var json, out var problem))
                return Failure(schema, $"the handler replaced '{name}': {problem}");
            changes.Add(new(name, json));
        }
        return InvocationResult.ForHandler(schema.QualifiedName, [], changes);
    }

    /// <summary>The context of one handler run: the request id and one client per port of <c>uses</c>. The port call
    /// counter is shared by the run's clients (idempotency key <c>&lt;requestId&gt;-&lt;invocation&gt;-&lt;call&gt;</c>).
    /// Without a request id (tests) the run gets a generated one and invocation 1.</summary>
    static HandlerContext Context(ContractSchema schema, HandlerInput call, PortGateway? ports, HandlerServices? services)
    {
        var requestId = call.RequestId ?? Guid.CreateVersion7().ToString("N");
        var invocation = call.Invocation ?? 1;
        var calls = 0;
        var feature = schema.QualifiedName[..Math.Max(schema.QualifiedName.LastIndexOf('.'), 0)];
        var clients = new Dictionary<string, IPortClient>(StringComparer.Ordinal);
        foreach (var port in schema.Uses)
            clients[port] = new Client(port, call.Subscriber, ports, requestId, invocation, () => ++calls);
        return new HandlerContext(requestId, name =>
        {
            if (clients.TryGetValue(name, out var client)) return client;
            if (feature.Length > 0 && clients.TryGetValue($"{feature}.{name}", out client)) return client;
            throw new PortUsageException(
                $"Port '{name}' is not in the uses of {schema.QualifiedName}. Declared ports: {(schema.Uses.Count == 0 ? "none" : string.Join(", ", schema.Uses))}.");
        }, services);
    }

    sealed class Client(string port, string? subscriber, PortGateway? gateway, string requestId, int invocation, Func<int> next) : IPortClient
    {
        public string Port => port;

        public PortValues Call(string operation, IReadOnlyDictionary<string, object?> input)
        {
            if (subscriber is not null)
                throw new PortUsageException($"Port calls are not allowed in a write made by event subscriber {subscriber} (ADR-0028).");
            if (gateway is null)
                throw new PortUsageException($"No port gateway is configured; {port} cannot be called.");
            return gateway.Call(new PortCallRequest(port, operation, input, requestId, invocation, next()));
        }
    }

    static InvocationResult Filter(ContractSchema schema, IRowFilter filter, JsonElement input)
    {
        var call = RowFilterInput.FromJson(input);
        if (call.Contract != schema.QualifiedName)
            throw new WireFormatException($"a row filter input is for contract '{call.Contract}', not '{schema.QualifiedName}'");
        if (call.Entity != schema.Input.QualifiedName)
            throw new WireFormatException($"a row filter input is for entity '{call.Entity}', but '{schema.QualifiedName}' filters '{schema.Input.QualifiedName}'");
        var condition = filter.Filter(call.ToContext());
        if (condition is null) return InvocationResult.ForRowFilter(schema.QualifiedName, null);
        using var doc = JsonDocument.Parse(condition.ToJson());
        return InvocationResult.ForRowFilter(schema.QualifiedName, doc.RootElement);
    }

    static InvocationResult Dispatch(ContractSchema schema, IEventSubscriber subscriber, JsonElement input)
    {
        var e = EventRecord.FromJson(schema.Input, input);
        var result = subscriber.Handle(e);
        if (result is null) return Failure(schema, "the subscriber returned no result.");
        if (!result.Valid) return InvocationResult.ForSubscriber(schema.QualifiedName, result.Refusal, []);
        var targets = schema.Targets!;
        var writes = new List<WriteRequest>(result.Writes.Count);
        foreach (var write in result.Writes)
        {
            switch (write)
            {
                case CreateWrite create:
                {
                    var name = targets.Qualify(create.Entity);
                    if (!targets.IsOwn(name)) return Failure(schema, OtherFeature(targets, name));
                    var entity = targets.FindEntity(name);
                    if (entity is null)
                        return Failure(schema, Unknown($"the subscriber created '{name}', which is not an entity of feature '{targets.Feature}'",
                            name, targets.Entities.Select(x => x.QualifiedName), "Entities"));
                    if (Values(entity, create.Values, out var values) is { } problem) return Failure(schema, problem);
                    writes.Add(new WriteRequest.Create(name, values));
                    break;
                }
                case RunWrite run:
                {
                    var name = targets.Qualify(run.Command);
                    if (!targets.IsOwn(name)) return Failure(schema, OtherFeature(targets, name));
                    var command = targets.FindCommand(name);
                    if (command is null)
                        return Failure(schema, Unknown($"the subscriber ran '{name}', which is not a custom command of feature '{targets.Feature}'",
                            name, targets.Commands.Select(x => x.Command), "Custom commands"));
                    if (Values(command.Input, run.Input, out var values) is { } problem) return Failure(schema, problem);
                    writes.Add(new WriteRequest.Run(name, run.Key, values));
                    break;
                }
                default:
                    return Failure(schema, $"the subscriber returned an unknown write {write?.GetType().Name ?? "null"}.");
            }
        }
        return InvocationResult.ForSubscriber(schema.QualifiedName, null, writes);
    }

    /// <summary>The values of a create or the input of a run as effect JSON, in order; null when they fit, otherwise
    /// the problem. An unknown name throws the record API's <see cref="UnknownFieldException"/>.</summary>
    static string? Values(EntitySchema schema, IReadOnlyDictionary<string, object?> given, out List<KeyValuePair<string, JsonElement>> values)
    {
        values = new List<KeyValuePair<string, JsonElement>>(given.Count);
        foreach (var (name, value) in given)
        {
            var field = schema.Find(name) ?? throw new UnknownFieldException(schema.QualifiedName, name, schema.Fields.Select(f => f.Name));
            if (!WireFormat.TryEffectJson(field, value, out var json))
                return $"the subscriber set '{name}' of '{schema.QualifiedName}' to {A(value!.GetType().Name)}, but '{name}' is {Is(field)}.";
            values.Add(new(name, json));
        }
        return null;
    }

    /// <summary>What a field is, for a misfit message: its type, or for a value field the value object whose ValueRecord
    /// or dictionary of parts (or null) it takes.</summary>
    static string Is(FieldSchema field) => field.Kind == FieldKind.Value
        ? $"a value field of {field.ValueObject}; give a ValueRecord or a dictionary of its parts, or null"
        : WireFormat.TypeName(field.Kind);

    static string OtherFeature(SubscriberTargets targets, string name) =>
        $"a subscriber writes in its own feature '{targets.Feature}' only; it wrote '{name}'.";

    /// <summary><c>&lt;what&gt;; did you mean 'X'?</c>, or <c>&lt;what&gt;. &lt;list&gt;: A, B.</c> without a close name
    /// (<c>none</c> for an empty list).</summary>
    static string Unknown(string what, string name, IEnumerable<string> known, string list)
    {
        var names = known.ToArray();
        return UnknownFieldException.Suggest(name, names) is { } suggestion
            ? $"{what}; did you mean '{suggestion}'?"
            : $"{what}. {list}: {(names.Length == 0 ? "none" : string.Join(", ", names))}.";
    }

    static InvocationResult Failure(ContractSchema schema, string message) =>
        InvocationResult.ForFailure(schema.QualifiedName, schema.Kind, Failed(schema.QualifiedName, message));

    /// <summary>"a String", "an Int32".</summary>
    static string A(string word) => ("aeiouAEIOU".Contains(word[0]) ? "an " : "a ") + word;

    /// <summary><c>Contract 'X' failed: &lt;message&gt;</c>.</summary>
    public static string Failed(string contract, string message) => $"Contract '{contract}' failed: {message}";

    /// <summary><c>Contract 'X' is not bound in this invoker.</c></summary>
    public static string UnknownContract(string contract) => $"Contract '{contract}' is not bound in this invoker.";
}
