using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using ContractKind = Karu.Extensions.Sdk.ContractKind;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Testing;

/// <summary>
/// Loads a model folder and one extension assembly for unit tests (design D13):
/// <code>
/// var host = ExtensionTestHost.Load("&lt;model folder&gt;", typeof(IsPremium).Assembly);
/// var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m, ["warrantyMonths"] = 6 });
/// bool premium = host.Calculate&lt;bool&gt;("Catalogue.IsPremium", product);
/// RuleOutcome outcome = host.Check("Catalogue.PremiumNeedsWarranty", product);
/// var input = host.Input("Catalogue.RepriceProduct", new() { ["percent"] = -12.5m });
/// HandlerOutcome h = host.Handle("Catalogue.RepriceProduct", product, input);   // Changes, Errors
/// var e = host.Event("Catalogue.ProductRepriced", sourceId: 7, new() { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });
/// SubscriberOutcome s = host.Dispatch("Catalogue.RecordPriceChange", e);       // Writes, Refusal
/// </code>
/// A value field is given as a nested dictionary of its parts (or null), as it arrives at runtime:
/// <c>host.Record("Customers.Customer", new() { ["billing"] = new Dictionary&lt;string, object?&gt; { ["city"] = "Berlin" } })</c>.
/// Handler changes and subscriber writes to a value field come back as an <see cref="ValueRecord"/> (or null).
/// Calls go through <see cref="InProcessInvoker"/> and the JSON wire format, as at runtime (add-handlers-and-events
/// design D9 for handlers and subscribers).
/// </summary>
public sealed class ExtensionTestHost
{
    readonly AppModel _model;
    readonly InProcessInvoker _invoker;
    readonly Dictionary<string, ContractSchema> _bound;
    readonly string _assembly;

    ExtensionTestHost(AppModel model, string root, string assembly, IReadOnlyList<BoundContract> bound)
    {
        _model = model;
        ModelRoot = root;
        _assembly = assembly;
        _invoker = new InProcessInvoker(bound);
        _bound = bound.ToDictionary(b => b.Schema.QualifiedName, b => b.Schema, StringComparer.Ordinal);
    }

    /// <summary>The absolute model folder.</summary>
    public string ModelRoot { get; }

    /// <summary>The application model built from the folder.</summary>
    public AppModel Model => _model;

    /// <summary>
    /// Builds the metamodel of <paramref name="modelFolder"/> and matches the classes of <paramref name="assembly"/>
    /// (already loaded in the test's context; no load context is used) against its contracts. Contracts the assembly
    /// does not implement are fine. Model errors, and every other mismatch, throw <see cref="ExtensionTestException"/>
    /// with the diagnostics as <c>karu validate</c> prints them.
    /// </summary>
    public static ExtensionTestHost Load(string modelFolder, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(modelFolder);
        ArgumentNullException.ThrowIfNull(assembly);
        var loaded = ModelLoader.Load(modelFolder);
        var build = MetamodelBuilder.Build(loaded);
        if (build.Model is not { } model)
        {
            var errors = ExtensionLoader.Sort(build.Diagnostics);
            throw new ExtensionTestException(Lines($"The model at {loaded.Root} has errors:", errors), errors);
        }

        var match = ContractMatcher.Match(model, [ExtensionAssembly.FromLoaded(assembly)], requireAll: false);
        if (match.Problems.Count > 0)
        {
            var problems = ExtensionLoader.Sort(match.Problems.Select(p => ExtensionLoader.Diagnose(p, loaded)).ToList());
            throw new ExtensionTestException(
                Lines($"Assembly {assembly.GetName().Name} does not match the model at {loaded.Root}:", problems), problems);
        }
        return new ExtensionTestHost(model, loaded.Root, assembly.GetName().Name!, match.Bound);
    }

    /// <summary>Builds a record of <paramref name="entity"/> (qualified, e.g. <c>Catalogue.Product</c>) with
    /// <see cref="EntityRecord.Create"/>: unset fields are null, an unknown field throws the SDK's
    /// <see cref="UnknownFieldException"/> (did-you-mean), a value of the wrong type its <see cref="FieldTypeException"/>.
    /// A value field takes a nested dictionary of its parts (an unknown part throws the same exception naming the value
    /// object); a child entity's record has no owner field. Computed fields may be set (rules see them); calculations reject them, as at runtime. An unknown entity throws
    /// <see cref="ExtensionTestException"/>.</summary>
    public EntityRecord Record(string entity, Dictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(values);
        var def = _model.FindEntity(entity) ?? throw new ExtensionTestException(
            $"The model has no entity '{entity}'.{Hint(entity, _model.Entities.Select(e => e.QualifiedName))}");
        return EntityRecord.Create(SchemaMap.Entity(def), values);
    }

    /// <summary>Runs calculation <paramref name="contract"/> on <paramref name="record"/> and reads its value as
    /// <typeparamref name="T"/> (the contract output's CLR type, or its nullable form). A failure, a computed value in the
    /// input, or a wrong <typeparamref name="T"/> throws <see cref="ExtensionTestException"/>.</summary>
    public T Calculate<T>(string contract, EntityRecord record)
    {
        var schema = Contract(contract, ContractKind.Calculation, "Calculate");
        CheckRecord(contract, schema, record);
        var result = Invoke(contract, record.ToJson());
        var output = schema.Output!.Value;
        var clr = WireFormat.ClrType(output);
        var requested = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        if (requested != clr && typeof(T) != typeof(object))
            throw new ExtensionTestException(
                $"Contract '{contract}' returns {WireFormat.TypeName(output)}; calculate it as {clr.Name}, not as {typeof(T).Name}.");
        var value = WireFormat.Read(output, result.Value!.Value);
        if (value is null)
        {
            if (typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is null)
                throw new ExtensionTestException($"Contract '{contract}' returned null; calculate it as {clr.Name}? instead.");
            return default!;
        }
        return (T)value;
    }

    /// <summary>Runs rule <paramref name="contract"/> on <paramref name="record"/>. A failure throws
    /// <see cref="ExtensionTestException"/> with the failure text.</summary>
    public RuleOutcome Check(string contract, EntityRecord record)
    {
        var schema = Contract(contract, ContractKind.Rule, "Check");
        CheckRecord(contract, schema, record);
        var result = Invoke(contract, record.ToJson());
        return new RuleOutcome(result.Valid!.Value, result.Errors);
    }

    /// <summary>Runs an approver resolver for a record and returns its ordered subject list.</summary>
    public IReadOnlyList<string> Resolve(string contract, EntityRecord record)
    {
        var schema = Contract(contract, ContractKind.ApproverResolver, "Resolve");
        CheckRecord(contract, schema, record);
        return Invoke(contract, record.ToJson()).Approvers;
    }

    /// <summary>Runs row filter <paramref name="contract"/> for a caller with this user name (null for none) and these
    /// roles, as the engine calls it: through <see cref="InProcessInvoker"/> and the JSON wire format. Returns the
    /// condition in the explicit form, or an unrestricted outcome when the filter returns null. A throwing filter, a
    /// contract of another kind and an unimplemented contract throw <see cref="ExtensionTestException"/> (a failure with its
    /// text, which names the contract).</summary>
    public RowFilterOutcome Filter(string contract, string? user, params string[] roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var schema = Contract(contract, ContractKind.RowFilter, "Filter");
        var result = Invoke(contract, new RowFilterInput(contract, schema.Input.QualifiedName, user, roles).ToJson());
        return new RowFilterOutcome(result.Condition is { } condition ? System.Text.Json.Nodes.JsonNode.Parse(condition.GetRawText()) : null);
    }

    /// <summary>Builds the input record of <paramref name="command"/> (qualified, e.g. <c>Catalogue.RepriceProduct</c>):
    /// named by the command, holding its input fields (none for an explicit standard command), unset ones null. An
    /// unknown input name throws the SDK's <see cref="UnknownFieldException"/> (did-you-mean), a value of the wrong type
    /// its <see cref="FieldTypeException"/>. An unknown command throws <see cref="ExtensionTestException"/>.</summary>
    public EntityRecord Input(string command, Dictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return EntityRecord.Create(SchemaMap.CommandInput(Command(command)), values);
    }

    /// <summary>Runs the command handler of <paramref name="command"/> on <paramref name="record"/> (a record of the
    /// command's entity, built with <see cref="Record"/>) and <paramref name="input"/> (built with <see cref="Input"/>),
    /// as the engine calls it. A command without a handler, a handler the assembly does not implement, a record or input
    /// of the wrong element, and a failure throw <see cref="ExtensionTestException"/> (a failure with its text).</summary>
    public HandlerOutcome Handle(string command, EntityRecord record, EntityRecord input)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(input);
        var def = Command(command);
        if (def.Handler is not { } handler)
            throw new ExtensionTestException($"Command '{def.QualifiedName}' has no handler.");
        var schema = Contract(handler, ContractKind.CommandHandler, "Handle");
        if (record.Entity != def.Entity)
            throw new ExtensionTestException(
                $"Command '{def.QualifiedName}' runs on a {def.Entity} record, not a {record.Entity} record.");
        if (input.Entity != def.QualifiedName)
            throw new ExtensionTestException(
                $"Command '{def.QualifiedName}' takes its own input, not the input of '{input.Entity}'; build it with Input(\"{def.QualifiedName}\", …).");
        if (record.ForCalculation || input.ForCalculation)
            throw new ExtensionTestException("A handler's record and input are not built for a calculation; build them with Record and Input.");
        var result = Invoke(handler, new HandlerInput(def.QualifiedName, record, input).ToJson());
        var changes = result.Changes
            .Select(c => new KeyValuePair<string, object?>(c.Key, WireFormat.ReadEffect(schema.Input.Find(c.Key)!, c.Value)))
            .ToArray();
        return new HandlerOutcome(result.Valid!.Value, changes, result.Errors);
    }

    /// <summary>Builds event <paramref name="event"/> (qualified, e.g. <c>Catalogue.ProductRepriced</c>) from record
    /// <paramref name="sourceId"/> with these field values (unset ones null), as the engine fills it. The source entity is
    /// <paramref name="sourceEntity"/> when given, otherwise the one entity whose commands emit the event; with none or
    /// several it must be given. An unknown field throws the SDK's <see cref="UnknownFieldException"/> (did-you-mean), a
    /// value of the wrong type its <see cref="FieldTypeException"/>; an unknown event or entity throws
    /// <see cref="ExtensionTestException"/>.</summary>
    public EventRecord Event(string @event, long sourceId, Dictionary<string, object?> values, string? sourceEntity = null)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ArgumentNullException.ThrowIfNull(values);
        var def = _model.FindEvent(@event) ?? throw new ExtensionTestException(
            $"The model declares no event '{@event}'.{Hint(@event, _model.Events.Select(e => e.QualifiedName))}");
        if (sourceEntity is null)
        {
            var emitters = _model.Commands.Where(c => c.Emits.Contains(def.QualifiedName)).Select(c => c.Entity).Distinct().ToArray();
            sourceEntity = emitters.Length == 1 ? emitters[0] : throw new ExtensionTestException(emitters.Length == 0
                ? $"No command emits event '{def.QualifiedName}'; pass its sourceEntity."
                : $"Event '{def.QualifiedName}' is emitted on {string.Join(", ", emitters)}; pass its sourceEntity.");
        }
        else if (_model.FindEntity(sourceEntity) is null)
            throw new ExtensionTestException(
                $"The model has no entity '{sourceEntity}'.{Hint(sourceEntity, _model.Entities.Select(e => e.QualifiedName))}");
        if (sourceId <= 0) throw new ExtensionTestException($"An event's source id is a record id (1 or more), not {sourceId}.");
        return EventRecord.Create(SchemaMap.Event(def), sourceEntity, sourceId, values);
    }

    /// <summary>Runs event handler <paramref name="contract"/> on <paramref name="event"/> (built with
    /// <see cref="Event"/>), as the engine dispatches it. An event the contract does not handle, a contract of another
    /// kind, and a failure throw <see cref="ExtensionTestException"/> (a failure with its text).</summary>
    public SubscriberOutcome Dispatch(string contract, EventRecord @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var schema = Contract(contract, ContractKind.EventHandler, "Dispatch");
        if (@event.Event != schema.Input.QualifiedName)
            throw new ExtensionTestException(
                $"Contract '{contract}' handles {schema.Input.QualifiedName} events, not {@event.Event} events.");
        var result = Invoke(contract, SubscriberInput.Write(@event));
        var targets = schema.Targets!;
        var writes = result.Writes.Select(w => w switch
        {
            WriteRequest.Create c => (SubscriberWrite)new CreateWrite(c.Entity, Typed(targets.FindEntity(c.Entity)!, c.Values)),
            WriteRequest.Run r => new RunWrite(r.Command, r.Id, Typed(targets.FindCommand(r.Command)!.Input, r.Input)),
            _ => throw new ExtensionTestException($"Contract '{contract}' returned an unknown write {w.GetType().Name}."),
        }).ToArray();
        return new SubscriberOutcome(result.Valid!.Value, writes, result.Refusal);
    }

    static Dictionary<string, object?> Typed(EntitySchema schema, IReadOnlyList<KeyValuePair<string, System.Text.Json.JsonElement>> values) =>
        values.ToDictionary(v => v.Key, v => WireFormat.ReadEffect(schema.Find(v.Key)!, v.Value), StringComparer.Ordinal);

    InvocationResult Invoke(string contract, System.Text.Json.JsonElement input)
    {
        // The result goes through its JSON text too, so both directions of the wire format are exercised.
        var result = InvocationResult.FromJson(_invoker.InvokeAsync(contract, input).GetAwaiter().GetResult().ToJson());
        if (result.Failure is { } failure) throw new ExtensionTestException(failure);
        return result;
    }

    CommandDef Command(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _model.Commands.FirstOrDefault(c => c.QualifiedName == command) ?? throw new ExtensionTestException(
            $"The model declares no command '{command}'.{Hint(command, _model.Commands.Select(c => c.QualifiedName))}");
    }

    /// <summary>The bound schema of <paramref name="contract"/>, which must be of <paramref name="kind"/>, the kind
    /// <paramref name="helper"/> runs.</summary>
    ContractSchema Contract(string contract, ContractKind kind, string helper)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var def = _model.FindContract(contract) ?? throw new ExtensionTestException(
            $"The model declares no contract '{contract}'.{Hint(contract, _model.Contracts.Select(c => c.QualifiedName))}");
        if (!_bound.TryGetValue(def.QualifiedName, out var schema))
            throw new ExtensionTestException($"Contract '{contract}' is not implemented in {_assembly}.");
        if (schema.Kind != kind)
            throw new ExtensionTestException($"Contract '{contract}' is {Use(schema.Kind)}, not {helper}.");
        return schema;
    }

    static void CheckRecord(string contract, ContractSchema schema, EntityRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Entity != schema.Input.QualifiedName)
            throw new ExtensionTestException(
                $"Contract '{contract}' takes a {schema.Input.QualifiedName} record, not a {record.Entity} record.");
    }

    /// <summary>What a contract of <paramref name="kind"/> is and which helper runs it.</summary>
    static string Use(ContractKind kind) => kind switch
    {
        ContractKind.Calculation => "a calculation; use Calculate",
        ContractKind.Rule => "a rule; use Check",
        ContractKind.CommandHandler => "a command handler; use Handle with a command that names it",
        ContractKind.EventHandler => "an event handler; use Dispatch",
        ContractKind.ApproverResolver => "an approver resolver; use Resolve",
        ContractKind.RowFilter => "a row filter; use Filter",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    static string Hint(string name, IEnumerable<string> known) =>
        UnknownFieldException.Suggest(name, known) is { } s ? $" Did you mean '{s}'?" : "";

    static string Lines(string header, IEnumerable<Diagnostic> diagnostics) =>
        string.Join(Environment.NewLine, diagnostics.Select(d => "  " + d).Prepend(header));
}
