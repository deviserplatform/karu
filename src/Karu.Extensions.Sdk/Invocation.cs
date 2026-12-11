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

    /// <summary>Invokes a handler with explicit transaction-local services. Older invokers keep their original behaviour.</summary>
    Task<InvocationResult> InvokeHandlerAsync(string contract, JsonElement input, HandlerServices services, CancellationToken ct = default)
        => InvokeAsync(contract, input, ct);
}

/// <summary>
/// The outcome of one contract call. Exactly one of <see cref="Value"/> (a calculation's value; JSON null when it
/// returned null), <see cref="Approvers"/> (a resolver's subjects), <see cref="Valid"/> (an outcome of a rule, command handler or event handler, with
/// <see cref="Errors"/>) and <see cref="Failure"/> is set. A valid command-handler outcome also holds
/// <see cref="Changes"/>, a valid event-handler outcome <see cref="Writes"/>.
/// JSON: <c>{"contract":"Catalogue.IsPremium","kind":"calculation","value":true}</c>,
/// <c>{"contract":"…","kind":"rule","valid":false,"errors":[{"field":"warrantyMonths","message":"…"}]}</c>,
/// <c>{"contract":"…","kind":"commandHandler","valid":true,"errors":[],"changes":{"price":110.00}}</c>,
/// <c>{"contract":"…","kind":"eventHandler","valid":true,"errors":[],"writes":[{"create":"Catalogue.PriceChange","values":{…}},{"run":"Catalogue.X","id":7,"input":{…}}]}</c>,
/// <c>{"contract":"…","kind":"eventHandler","valid":false,"errors":[{"field":null,"message":"…"}]}</c>,
/// <c>{"contract":"…","kind":"approverResolver","approvers":["dev:manager.dev"]}</c>,
/// <c>{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","condition":{"field":"status","op":"ne","value":"Draft"}}</c>
/// (a row filter's <c>condition</c> is always present on success; JSON <c>null</c> means no restriction),
/// <c>{"contract":"…","kind":"calculation","failure":"Contract '…' failed: boom"}</c>. <c>kind</c> is left out of a
/// failure for a contract the invoker does not know. <c>changes</c> and <c>writes</c> are always present on a valid
/// outcome of their kind (maybe empty) and never elsewhere. Approvers is present only on a successful resolver result
/// (maybe empty), with no value, valid, errors, changes or writes. Reference values in writes are ids (JSON integers).
/// </summary>
public sealed class InvocationResult
{
    InvocationResult(string contract, ContractKind? kind, JsonElement? value, bool? valid, IReadOnlyList<RuleError> errors, string? failure,
        IReadOnlyList<KeyValuePair<string, JsonElement>>? changes = null, IReadOnlyList<WriteRequest>? writes = null,
        IReadOnlyList<string>? approvers = null, JsonElement? condition = null, string? port = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(contract);
        Contract = contract;
        Kind = kind;
        Value = value;
        Valid = valid;
        Errors = errors;
        Failure = failure;
        Changes = changes ?? [];
        Writes = writes ?? [];
        Approvers = approvers ?? [];
        Condition = condition;
        Port = port;
    }

    /// <summary>A row filter's result: the condition as explicit-form JSON, or null for no restriction. The grammar is
    /// not checked here; the engine parses and validates it against the model.</summary>
    /// <exception cref="ArgumentException">A condition that is not a JSON object.</exception>
    public static InvocationResult ForRowFilter(string contract, JsonElement? condition)
    {
        if (condition is { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined }) condition = null;
        if (condition is { } c && c.ValueKind != JsonValueKind.Object)
            throw new ArgumentException($"A row filter condition is a JSON object, not {c.ValueKind}.", nameof(condition));
        return new(contract, ContractKind.RowFilter, null, null, [], null, condition: condition?.Clone());
    }

    /// <summary>A calculation's value as wire-format JSON (a JSON null element for a null result).</summary>
    public static InvocationResult ForValue(string contract, JsonElement value) =>
        new(contract, ContractKind.Calculation, value.Clone(), null, [], null);

    /// <summary>A resolver's selected stable subjects, defensively copied in order; duplicates are preserved for the
    /// engine. Empty lists are valid. No persistence or configured-identity lookup happens here.</summary>
    /// <exception cref="ArgumentException">A null, empty or whitespace-only subject.</exception>
    public static InvocationResult ForApprovers(string contract, IReadOnlyList<string> approvers)
    {
        ArgumentNullException.ThrowIfNull(approvers);
        var subjects = approvers.ToArray();
        if (subjects.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("A resolver subject must be a non-blank string.", nameof(approvers));
        return new(contract, ContractKind.ApproverResolver, null, null, [], null,
            approvers: Array.AsReadOnly(subjects));
    }

    /// <summary>A rule's outcome: valid when there are no errors.</summary>
    public static InvocationResult ForOutcome(string contract, IReadOnlyList<RuleError> errors)
    {
        CheckErrors(errors);
        return new(contract, ContractKind.Rule, null, errors.Count == 0, errors.ToArray(), null);
    }

    /// <summary>A command handler's outcome: valid when there are no errors, then with its changes (field name to an
    /// effect value, see <see cref="WireFormat.WriteEffect"/>) in order. An invalid outcome has no changes.</summary>
    /// <exception cref="ArgumentException">Changes on an invalid outcome, or a change name that is empty or repeated.</exception>
    public static InvocationResult ForHandler(string contract, IReadOnlyList<RuleError> errors, IReadOnlyList<KeyValuePair<string, JsonElement>> changes)
    {
        CheckErrors(errors);
        ArgumentNullException.ThrowIfNull(changes);
        if (errors.Count > 0 && changes.Count > 0)
            throw new ArgumentException("An invalid handler outcome has no changes.", nameof(changes));
        return new(contract, ContractKind.CommandHandler, null, errors.Count == 0, errors.ToArray(), null,
            changes: WriteRequest.CopyValues(changes, "change", nameof(changes)));
    }

    /// <summary>An event handler's outcome: a refusal (valid false, one error with no field, no writes) when
    /// <paramref name="refusal"/> is set, otherwise valid with the writes in order.</summary>
    /// <exception cref="ArgumentException">Writes with a refusal, or an empty refusal.</exception>
    public static InvocationResult ForSubscriber(string contract, string? refusal, IReadOnlyList<WriteRequest> writes)
    {
        ArgumentNullException.ThrowIfNull(writes);
        if (writes.Any(w => w is null)) throw new ArgumentNullException(nameof(writes));
        if (refusal is not null)
        {
            if (refusal.Length == 0) throw new ArgumentException("A subscriber refusal needs a message.", nameof(refusal));
            if (writes.Count > 0) throw new ArgumentException("A refused subscriber outcome has no writes.", nameof(writes));
            return new(contract, ContractKind.EventHandler, null, false, [new RuleError(null, refusal)], null);
        }
        return new(contract, ContractKind.EventHandler, null, true, [], null, writes: writes.ToArray());
    }

    /// <summary>A failure; <paramref name="kind"/> is null when the contract is not known.</summary>
    public static InvocationResult ForFailure(string contract, ContractKind? kind, string failure)
    {
        ArgumentException.ThrowIfNullOrEmpty(failure);
        return new(contract, kind, null, null, [], failure);
    }

    /// <summary>A failure of a port call: as <see cref="ForFailure"/>, plus the qualified name of the port that failed
    /// (<c>"port":"Customers.TaxRegistry"</c>). The platform answers it as a port failure, not an extension failure.</summary>
    /// <exception cref="ArgumentException">An empty failure or port.</exception>
    public static InvocationResult ForPortFailure(string contract, ContractKind? kind, string failure, string port)
    {
        ArgumentException.ThrowIfNullOrEmpty(failure);
        ArgumentException.ThrowIfNullOrEmpty(port);
        return new(contract, kind, null, null, [], failure, port: port);
    }

    static void CheckErrors(IReadOnlyList<RuleError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Any(e => e is null)) throw new ArgumentNullException(nameof(errors));
    }

    /// <summary>The contract's qualified name, e.g. <c>Catalogue.IsPremium</c>.</summary>
    public string Contract { get; }
    /// <summary>The contract's kind; null only for a failure on a contract the invoker does not know.</summary>
    public ContractKind? Kind { get; }
    /// <summary>A calculation's value as wire-format JSON; null when this is not a calculation value.</summary>
    public JsonElement? Value { get; }
    /// <summary>An outcome (rule, command handler, event handler); null when this is not an outcome.</summary>
    public bool? Valid { get; }
    /// <summary>An outcome's errors in order; empty otherwise. A refused subscriber has exactly one, with no field.</summary>
    public IReadOnlyList<RuleError> Errors { get; }
    /// <summary>The failure text; null on success.</summary>
    public string? Failure { get; }
    /// <summary>A valid command-handler outcome's changes in order (field name, effect value as JSON); empty otherwise.</summary>
    public IReadOnlyList<KeyValuePair<string, JsonElement>> Changes { get; }
    /// <summary>A valid event-handler outcome's writes in order, with qualified names; empty otherwise.</summary>
    public IReadOnlyList<WriteRequest> Writes { get; }
    /// <summary>A resolver's stable identity subjects in order; empty for every other result.</summary>
    public IReadOnlyList<string> Approvers { get; }
    /// <summary>A successful row filter's condition (explicit-form JSON); null for no restriction and for every other result.
    /// Check <see cref="Failure"/> first: a failed row filter has no condition either.</summary>
    public JsonElement? Condition { get; }
    /// <summary>The qualified port whose call failed (<see cref="ForPortFailure"/>); null for every other result.</summary>
    public string? Port { get; }
    /// <summary>A refused subscriber's message; null otherwise.</summary>
    public string? Refusal => Kind == ContractKind.EventHandler && Valid == false ? Errors[0].Message : null;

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
            if (valid)
                switch (Kind)
                {
                    case ContractKind.CommandHandler:
                        writer.WritePropertyName("changes");
                        WriteRequest.WriteValues(writer, Changes);
                        break;
                    case ContractKind.EventHandler:
                        writer.WriteStartArray("writes");
                        foreach (var w in Writes) w.WriteTo(writer);
                        writer.WriteEndArray();
                        break;
                    case ContractKind.Rule:
                    case ContractKind.Calculation:
                    case ContractKind.ApproverResolver:
                    case ContractKind.RowFilter:
                    case null:
                        break;
                }
        }
        if (Kind == ContractKind.RowFilter && Failure is null)
        {
            writer.WritePropertyName("condition");
            if (Condition is { } condition) condition.WriteTo(writer);
            else writer.WriteNullValue();
        }
        if (Kind == ContractKind.ApproverResolver && Failure is null)
        {
            writer.WriteStartArray("approvers");
            foreach (var subject in Approvers) writer.WriteStringValue(subject);
            writer.WriteEndArray();
        }
        if (Failure is not null) writer.WriteString("failure", Failure);
        if (Port is not null) writer.WriteString("port", Port);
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

    /// <summary>Reads a result strictly: unknown properties, a wrong JSON kind, not exactly one of value, valid, approvers and
    /// failure, <c>changes</c> or <c>writes</c> on another kind or on an invalid outcome, a valid handler or subscriber
    /// outcome without them, a resolver without an array of non-blank strings or with another variant's properties,
    /// or a refused subscriber outcome without exactly one error with no field throw
    /// <see cref="WireFormatException"/>.</summary>
    public static InvocationResult FromJson(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad($"must be a JSON object, not {json.ValueKind}");
        string? contract = null, failure = null, port = null;
        ContractKind? kind = null;
        JsonElement? value = null;
        bool? valid = null;
        List<RuleError>? errors = null;
        IReadOnlyList<KeyValuePair<string, JsonElement>>? changes = null;
        List<WriteRequest>? writes = null;
        List<string>? approvers = null;
        JsonElement? condition = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            if (!seen.Add(p.Name)) throw Bad($"has property '{p.Name}' twice");
            switch (p.Name)
            {
                case "contract": contract = Str(p); break;
                case "kind": kind = ParseKind(Str(p)); break;
                case "value": value = p.Value.Clone(); break;
                case "valid":
                    valid = p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.Value.GetBoolean() : throw Bad("has a valid that is not a boolean");
                    break;
                case "errors": errors = ReadErrors(p.Value); break;
                case "failure": failure = Str(p); break;
                case "port": port = Str(p); if (port.Length == 0) throw Bad("has an empty port"); break;
                case "changes": changes = WriteRequest.ReadValues(p.Value, "an invocation result's changes"); break;
                case "writes": writes = ReadWrites(p.Value); break;
                case "approvers":
                    if (p.Value.ValueKind != JsonValueKind.Array) throw Bad("has approvers that are not an array");
                    approvers = p.Value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String
                        ? v.GetString()! : throw Bad("has an approver that is not a string")).ToList();
                    break;
                case "condition":
                    condition = p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Null
                        ? p.Value.Clone() : throw Bad("has a condition that is neither an object nor null");
                    break;
                default: throw Bad($"has the unknown property '{p.Name}'");
            }
        }
        if (string.IsNullOrEmpty(contract)) throw Bad("has no contract");
        if (port is not null && failure is null) throw Bad("has a port, which only a failure carries");
        if ((value is null ? 0 : 1) + (valid is null ? 0 : 1) + (failure is null ? 0 : 1) + (approvers is null ? 0 : 1) + (condition is null ? 0 : 1) != 1)
            throw Bad("holds exactly one of value, valid, approvers, condition and failure");
        if (condition is not null)
        {
            if (kind != ContractKind.RowFilter) throw Bad("has a condition, so its kind is rowFilter");
            if (errors is not null || changes is not null || writes is not null)
                throw Bad("has errors, changes or writes on a row filter result");
            return ForRowFilter(contract, condition);
        }
        if (approvers is not null)
        {
            if (kind != ContractKind.ApproverResolver) throw Bad("has approvers, so its kind is approverResolver");
            if (errors is not null || changes is not null || writes is not null)
                throw Bad("has errors, changes or writes on a resolver result");
            if (approvers.Any(string.IsNullOrWhiteSpace)) throw Bad("has a blank approver subject");
            return ForApprovers(contract, approvers);
        }
        if (failure is not null)
        {
            if (errors is not null) throw Bad("has errors on a failure");
            if (changes is not null) throw Bad("has changes on a failure");
            if (writes is not null) throw Bad("has writes on a failure");
            return port is null ? ForFailure(contract, kind, failure) : ForPortFailure(contract, kind, failure, port);
        }
        if (value is not null)
        {
            if (kind != ContractKind.Calculation) throw Bad("has a value, so its kind is calculation");
            if (errors is not null) throw Bad("has errors on a calculation value");
            if (changes is not null) throw Bad("has changes on a calculation value");
            if (writes is not null) throw Bad("has writes on a calculation value");
            return ForValue(contract, value.Value);
        }
        if (errors is null) throw Bad("has valid but no errors list");
        if (valid != (errors.Count == 0)) throw Bad("is valid exactly when its errors list is empty");
        switch (kind)
        {
            case ContractKind.Rule:
                if (changes is not null) throw Bad("has changes on a rule outcome; only a command handler returns changes");
                if (writes is not null) throw Bad("has writes on a rule outcome; only an event handler returns writes");
                return ForOutcome(contract, errors);
            case ContractKind.CommandHandler:
                if (writes is not null) throw Bad("has writes on a command handler outcome; only an event handler returns writes");
                if (valid == true && changes is null) throw Bad("is a valid command handler outcome without changes");
                if (valid == false && changes is not null) throw Bad("has changes on an invalid outcome");
                return ForHandler(contract, errors, changes ?? []);
            case ContractKind.EventHandler:
                if (changes is not null) throw Bad("has changes on an event handler outcome; only a command handler returns changes");
                if (valid == true)
                {
                    if (writes is null) throw Bad("is a valid event handler outcome without writes");
                    return ForSubscriber(contract, null, writes);
                }
                if (writes is not null) throw Bad("has writes on an invalid outcome");
                if (errors.Count != 1 || errors[0].Field is not null)
                    throw Bad("is a refused event handler outcome, which holds exactly one error with field null");
                return ForSubscriber(contract, errors[0].Message, []);
            case ContractKind.Calculation:
            case ContractKind.ApproverResolver:
            case ContractKind.RowFilter:
            case null:
                throw Bad("has valid, so its kind is rule, commandHandler or eventHandler");
            default:
                throw new ArgumentOutOfRangeException(nameof(json), kind, null);
        }
    }

    static List<WriteRequest> ReadWrites(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Array) throw Bad("has writes that are not an array");
        return json.EnumerateArray().Select(WriteRequest.FromJson).ToList();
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

    /// <summary>The JSON name of a kind: calculation, rule, commandHandler, eventHandler, approverResolver or rowFilter.</summary>
    public static string KindName(ContractKind kind) => kind switch
    {
        ContractKind.Calculation => "calculation",
        ContractKind.Rule => "rule",
        ContractKind.CommandHandler => "commandHandler",
        ContractKind.EventHandler => "eventHandler",
        ContractKind.ApproverResolver => "approverResolver",
        ContractKind.RowFilter => "rowFilter",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    static ContractKind ParseKind(string name) => name switch
    {
        "calculation" => ContractKind.Calculation,
        "rule" => ContractKind.Rule,
        "commandHandler" => ContractKind.CommandHandler,
        "eventHandler" => ContractKind.EventHandler,
        "approverResolver" => ContractKind.ApproverResolver,
        "rowFilter" => ContractKind.RowFilter,
        var other => throw Bad($"has kind '{other}'; kind is calculation, rule, commandHandler, eventHandler, approverResolver or rowFilter"),
    };

    static WireFormatException Bad(string what) => new($"an invocation result {what}");

    public override string ToString() => ToJson();
}

/// <summary>
/// One write of a valid event-handler outcome, as the engine sees it: names qualified, values as wire-format JSON
/// (references as ids). <see cref="Create"/>: <c>{"create":"Catalogue.PriceChange","values":{…}}</c>;
/// <see cref="Run"/>: <c>{"run":"Catalogue.X","id":7,"input":{…}}</c>.
/// </summary>
public abstract class WriteRequest
{
    private protected WriteRequest() { }

    /// <summary>Create a record of <see cref="Entity"/> with these values in order.</summary>
    public sealed class Create : WriteRequest
    {
        /// <exception cref="ArgumentException">An unqualified entity, or a value name that is empty or repeated.</exception>
        public Create(string entity, IReadOnlyList<KeyValuePair<string, JsonElement>> values)
        {
            Entity = Qualified(entity, nameof(entity));
            ArgumentNullException.ThrowIfNull(values);
            Values = CopyValues(values, "value", nameof(values));
        }

        /// <summary>The entity's qualified name, e.g. <c>Catalogue.PriceChange</c>.</summary>
        public string Entity { get; }
        public IReadOnlyList<KeyValuePair<string, JsonElement>> Values { get; }

        public override void WriteTo(Utf8JsonWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.WriteStartObject();
            writer.WriteString("create", Entity);
            writer.WritePropertyName("values");
            WriteValues(writer, Values);
            writer.WriteEndObject();
        }
    }

    /// <summary>Run the custom command <see cref="Command"/> on the record with key <see cref="Key"/> with this input in
    /// order. The id is a JSON number for an integer key and a string otherwise. Read from JSON without the target
    /// entity's schema, a string that is a canonical uuid gives a uuid key and any other string a string key; a consumer
    /// that knows the target's key type parses <c>Key.Text</c> with it.</summary>
    public sealed class Run : WriteRequest
    {
        /// <exception cref="ArgumentException">An unqualified command, or an input name that is empty or repeated.</exception>
        public Run(string command, RecordKey key, IReadOnlyList<KeyValuePair<string, JsonElement>> input)
        {
            Command = Qualified(command, nameof(command));
            ArgumentNullException.ThrowIfNull(key);
            ArgumentNullException.ThrowIfNull(input);
            Key = key;
            Input = CopyValues(input, "input", nameof(input));
        }

        /// <exception cref="ArgumentException">An unqualified command, or an input name that is empty or repeated.</exception>
        public Run(string command, long id, IReadOnlyList<KeyValuePair<string, JsonElement>> input)
            : this(command, RecordKey.Of(id), input) { }

        /// <summary>As the <see cref="long"/> constructor, for an int id.</summary>
        public Run(string command, int id, IReadOnlyList<KeyValuePair<string, JsonElement>> input)
            : this(command, RecordKey.Of((long)id), input) { }

        /// <summary>The command's qualified name, e.g. <c>Inventory.AdjustStock</c>.</summary>
        public string Command { get; }
        /// <summary>The key of the record the command runs on.</summary>
        public RecordKey Key { get; }
        /// <summary>The key as a <see cref="long"/> for an integer key; throws <see cref="InvalidOperationException"/>
        /// naming <see cref="Key"/> otherwise.</summary>
        public long Id => KeyText.AsLong(Key, Command);
        public IReadOnlyList<KeyValuePair<string, JsonElement>> Input { get; }

        public override void WriteTo(Utf8JsonWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.WriteStartObject();
            writer.WriteString("run", Command);
            KeyText.WriteKey(writer, "id", Key);
            writer.WritePropertyName("input");
            WriteValues(writer, Input);
            writer.WriteEndObject();
        }
    }

    public abstract void WriteTo(Utf8JsonWriter writer);

    /// <summary>Reads one write strictly: exactly <c>create</c> and <c>values</c>, or exactly <c>run</c>, <c>id</c> and
    /// <c>input</c>.</summary>
    public static WriteRequest FromJson(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad($"must be a JSON object, not {json.ValueKind}");
        string? create = null, run = null;
        RecordKey? id = null;
        IReadOnlyList<KeyValuePair<string, JsonElement>>? values = null, input = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            if (!seen.Add(p.Name)) throw Bad($"has property '{p.Name}' twice");
            switch (p.Name)
            {
                case "create": create = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : throw Bad("has a create that is not a string"); break;
                case "run": run = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : throw Bad("has a run that is not a string"); break;
                case "id":
                    id = KeyText.ReadKey(p.Value) ?? throw Bad("has an id that is not a JSON integer or string");
                    break;
                case "values": values = ReadValues(p.Value, "a write's values"); break;
                case "input": input = ReadValues(p.Value, "a write's input"); break;
                default: throw Bad($"has the unknown property '{p.Name}'");
            }
        }
        try
        {
            if (create is not null && run is null && id is null && input is null)
                return new Create(create, values ?? throw Bad("is a create without values"));
            if (run is not null && create is null && values is null)
                return new Run(run, id ?? throw Bad("is a run without an id"), input ?? throw Bad("is a run without input"));
        }
        catch (ArgumentException e)
        {
            throw Bad($"is malformed: {e.Message}");
        }
        throw Bad("is either { create, values } or { run, id, input }");
    }

    /// <summary>The write as compact JSON text.</summary>
    public override string ToString()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static string Qualified(string name, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(name, paramName);
        var dot = name.IndexOf('.');
        if (dot <= 0 || dot == name.Length - 1 || name.IndexOf('.', dot + 1) >= 0)
            throw new ArgumentException($"A write names '{name}'; names in written results are qualified (Feature.Name).", paramName);
        return name;
    }

    internal static IReadOnlyList<KeyValuePair<string, JsonElement>> CopyValues(IReadOnlyList<KeyValuePair<string, JsonElement>> values, string what, string paramName)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var copy = new List<KeyValuePair<string, JsonElement>>(values.Count);
        foreach (var (name, value) in values)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException($"A {what} needs a field name.", paramName);
            if (!seen.Add(name)) throw new ArgumentException($"The {what} '{name}' is given twice.", paramName);
            copy.Add(new(name, value.Clone()));
        }
        return copy.AsReadOnly();
    }

    internal static void WriteValues(Utf8JsonWriter writer, IReadOnlyList<KeyValuePair<string, JsonElement>> values)
    {
        writer.WriteStartObject();
        foreach (var (name, value) in values)
        {
            writer.WritePropertyName(name);
            value.WriteTo(writer);
        }
        writer.WriteEndObject();
    }

    internal static IReadOnlyList<KeyValuePair<string, JsonElement>> ReadValues(JsonElement json, string what)
    {
        if (json.ValueKind != JsonValueKind.Object) throw new WireFormatException($"{what} must be a JSON object, not {json.ValueKind}");
        var list = new List<KeyValuePair<string, JsonElement>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            if (p.Name.Length == 0) throw new WireFormatException($"{what} has an empty field name");
            if (!seen.Add(p.Name)) throw new WireFormatException($"{what} has '{p.Name}' twice");
            list.Add(new(p.Name, p.Value.Clone()));
        }
        return list.AsReadOnly();
    }

    static WireFormatException Bad(string what) => new($"a subscriber write {what}");
}

/// <summary>
/// The input of a command handler call:
/// <c>{"command":"Catalogue.RepriceProduct","record":{…record wire format…},"input":{"percent":10}}</c>, optionally followed by
/// <c>"requestId":"…","invocation":1,"subscriber":"Catalogue.X"</c> (each written only when set). The record holds
/// every field, computed ones included; the input record is named by the command's qualified name and holds its input
/// fields (none for an explicit standard command).
/// </summary>
public sealed class HandlerInput
{
    /// <exception cref="ArgumentException">An empty command, an input record not named <paramref name="command"/> or with an
    /// id field, or a record or input built for a calculation.</exception>
    public HandlerInput(string command, EntityRecord record, EntityRecord input, string? requestId = null, int? invocation = null, string? subscriber = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(command);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(input);
        if (input.Entity != command)
            throw new ArgumentException($"The input record of command '{command}' is named '{input.Entity}'.", nameof(input));
        if (input.Schema.IdField is not null)
            throw new ArgumentException($"The input of command '{command}' has no id field.", nameof(input));
        if (record.ForCalculation || input.ForCalculation)
            throw new ArgumentException("A handler's record and input are not built for a calculation: every field is readable.", record.ForCalculation ? nameof(record) : nameof(input));
        if (requestId is "") throw new ArgumentException("A request id is not empty.", nameof(requestId));
        if (invocation is < 1) throw new ArgumentException($"The invocation counts from 1, not {invocation}.", nameof(invocation));
        if (subscriber is "") throw new ArgumentException("A subscriber is a qualified contract name.", nameof(subscriber));
        Command = command;
        Record = record;
        Input = input;
        RequestId = requestId;
        Invocation = invocation;
        Subscriber = subscriber;
    }

    /// <summary>The command's qualified name, e.g. <c>Catalogue.RepriceProduct</c>.</summary>
    public string Command { get; }
    /// <summary>The record as the command would store it.</summary>
    public EntityRecord Record { get; }
    /// <summary>The command's input values.</summary>
    public EntityRecord Input { get; }
    /// <summary>The request id of the root write; null when not set. JSON <c>requestId</c>, written only when set.</summary>
    public string? RequestId { get; }
    /// <summary>Which handler run of the root write this is, from 1 (it numbers the idempotency keys); null when not set.
    /// JSON <c>invocation</c>.</summary>
    public int? Invocation { get; }
    /// <summary>The qualified event handler contract whose returned write runs this command; null for a write made by a
    /// client. Port calls are refused then. JSON <c>subscriber</c>.</summary>
    public string? Subscriber { get; }

    public JsonElement ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        writer.WriteString("command", Command);
        writer.WritePropertyName("record");
        Record.WriteTo(writer);
        writer.WritePropertyName("input");
        Input.WriteTo(writer);
        if (RequestId is not null) writer.WriteString("requestId", RequestId);
        if (Invocation is { } invocation) writer.WriteNumber("invocation", invocation);
        if (Subscriber is not null) writer.WriteString("subscriber", Subscriber);
        writer.WriteEndObject();
    }

    public override string ToString()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The command name of a handler input, with the same strict shape checks as <see cref="FromJson"/> but
    /// without schemas (so a caller can pick the command's input schema first).</summary>
    public static string ReadCommand(JsonElement json) => ReadShape(json).Command;

    /// <summary>Reads a handler input strictly: an object with exactly <c>command</c> (equal to
    /// <paramref name="inputSchema"/>'s name), <c>record</c> and <c>input</c>. Shape errors throw
    /// <see cref="WireFormatException"/>, unknown fields <see cref="UnknownFieldException"/>.</summary>
    public static HandlerInput FromJson(JsonElement json, EntitySchema recordSchema, EntitySchema inputSchema)
    {
        ArgumentNullException.ThrowIfNull(recordSchema);
        ArgumentNullException.ThrowIfNull(inputSchema);
        var (command, record, input, requestId, invocation, subscriber) = ReadShape(json);
        if (command != inputSchema.QualifiedName)
            throw new WireFormatException($"a handler input is for command '{command}', not '{inputSchema.QualifiedName}'");
        return new(command, EntityRecord.FromJson(recordSchema, record), EntityRecord.FromJson(inputSchema, input), requestId, invocation, subscriber);
    }

    static (string Command, JsonElement Record, JsonElement Input, string? RequestId, int? Invocation, string? Subscriber) ReadShape(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad($"must be a JSON object, not {json.ValueKind}");
        string? command = null, requestId = null, subscriber = null;
        int? invocation = null;
        JsonElement? record = null, input = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            if (!seen.Add(p.Name)) throw Bad($"has property '{p.Name}' twice");
            switch (p.Name)
            {
                case "command": command = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : throw Bad("has a command that is not a string"); break;
                case "record": record = p.Value.ValueKind == JsonValueKind.Object ? p.Value : throw Bad("has a record that is not an object"); break;
                case "input": input = p.Value.ValueKind == JsonValueKind.Object ? p.Value : throw Bad("has an input that is not an object"); break;
                case "requestId":
                    requestId = p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length > 0 ? p.Value.GetString() : throw Bad("has a requestId that is not a non-empty string");
                    break;
                case "invocation":
                    invocation = p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var n) && n >= 1 ? n : throw Bad("has an invocation that is not a JSON integer of 1 or more");
                    break;
                case "subscriber":
                    subscriber = p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length > 0 ? p.Value.GetString() : throw Bad("has a subscriber that is not a non-empty string");
                    break;
                default: throw Bad($"has the unknown property '{p.Name}'");
            }
        }
        if (string.IsNullOrEmpty(command)) throw Bad("has no command");
        if (record is null) throw Bad("has no record");
        if (input is null) throw Bad("has no input");
        return (command, record.Value, input.Value, requestId, invocation, subscriber);
    }

    static WireFormatException Bad(string what) => new($"a handler input {what}");
}

/// <summary>The input of an event handler call: the event's wire format (<see cref="EventRecord"/>), e.g.
/// <c>{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55","price":110.00,"percent":10}}</c>.</summary>
public static class SubscriberInput
{
    /// <summary>The subscriber input for the event.</summary>
    public static JsonElement Write(EventRecord e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.ToJson();
    }

    /// <summary>The event name of a subscriber input (strict shape checks, no schema).</summary>
    public static string ReadEvent(JsonElement json) => EventRecord.ReadEventName(json);

    /// <summary>Reads a subscriber input strictly on the event's schema (see <see cref="EventRecord.FromJson"/>).</summary>
    public static EventRecord Read(EntitySchema eventSchema, JsonElement json) => EventRecord.FromJson(eventSchema, json);
}


/// <summary>
/// The input of a row filter call, the engine's request context (no record):
/// <c>{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","entity":"Catalogue.Product","user":"sales.dev","roles":["Sales"]}</c>.
/// <c>user</c> is JSON null when the caller has none; <c>roles</c> are sorted ordinally and without duplicates.
/// </summary>
public sealed class RowFilterInput
{
    /// <exception cref="ArgumentException">An empty contract or entity, or an empty role.</exception>
    public RowFilterInput(string contract, string entity, string? user, IEnumerable<string> roles, string? subject = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(contract);
        ArgumentException.ThrowIfNullOrEmpty(entity);
        ArgumentNullException.ThrowIfNull(roles);
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            ArgumentException.ThrowIfNullOrEmpty(role, nameof(roles));
            set.Add(role);
        }
        Contract = contract;
        Entity = entity;
        User = user;
        Subject = subject;
        Roles = set.ToArray();
    }

    /// <summary>The contract's qualified name.</summary>
    public string Contract { get; }
    /// <summary>The filtered entity's qualified name.</summary>
    public string Entity { get; }
    public string? User { get; }
    public string? Subject { get; }
    public IReadOnlyList<string> Roles { get; }

    /// <summary>The context a row filter receives.</summary>
    public RowFilterContext ToContext() => new(Entity, User, new HashSet<string>(Roles, StringComparer.Ordinal)) { Subject = Subject };

    public JsonElement ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        writer.WriteString("contract", Contract);
        writer.WriteString("kind", InvocationResult.KindName(ContractKind.RowFilter));
        writer.WriteString("entity", Entity);
        if (User is null) writer.WriteNull("user");
        else writer.WriteString("user", User);
        if (Subject is not null) writer.WriteString("subject", Subject);
        writer.WriteStartArray("roles");
        foreach (var role in Roles) writer.WriteStringValue(role);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    public override string ToString()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Reads a row filter input strictly: an object with exactly <c>contract</c>, <c>kind</c> (rowFilter),
    /// <c>entity</c>, <c>user</c> (string or null) and <c>roles</c> (an array of non-empty strings). Anything else throws
    /// <see cref="WireFormatException"/>.</summary>
    public static RowFilterInput FromJson(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw Bad($"must be a JSON object, not {json.ValueKind}");
        string? contract = null, entity = null, user = null, subject = null;
        var hasUser = false;
        var kindOk = false;
        List<string>? roles = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in json.EnumerateObject())
        {
            if (!seen.Add(p.Name)) throw Bad($"has property '{p.Name}' twice");
            switch (p.Name)
            {
                case "contract": contract = Str(p); break;
                case "entity": entity = Str(p); break;
                case "kind":
                    kindOk = Str(p) == InvocationResult.KindName(ContractKind.RowFilter) ? true : throw Bad("has a kind other than rowFilter");
                    break;
                case "subject": subject = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : throw Bad("has an invalid subject"); break;
                case "user":
                    hasUser = true;
                    user = p.Value.ValueKind == JsonValueKind.Null ? null : Str(p);
                    break;
                case "roles":
                    if (p.Value.ValueKind != JsonValueKind.Array) throw Bad("has roles that are not an array");
                    roles = p.Value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String && v.GetString()!.Length > 0
                        ? v.GetString()! : throw Bad("has a role that is not a non-empty string")).ToList();
                    break;
                default: throw Bad($"has the unknown property '{p.Name}'");
            }
        }
        if (string.IsNullOrEmpty(contract)) throw Bad("has no contract");
        if (!kindOk) throw Bad("has no kind");
        if (string.IsNullOrEmpty(entity)) throw Bad("has no entity");
        if (!hasUser) throw Bad("has no user (use null for none)");
        if (roles is null) throw Bad("has no roles");
        return new RowFilterInput(contract, entity, user, roles, subject);
    }

    static string Str(JsonProperty p) =>
        p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : throw Bad($"has a {p.Name} that is not a string");

    static WireFormatException Bad(string what) => new($"a row filter input {what}");
}
