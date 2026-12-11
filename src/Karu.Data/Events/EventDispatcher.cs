using System.Text.Json;
using System.Text.Json.Nodes;
using Karu.Data.Records;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using SdkKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Data.Events;

/// <summary>
/// D7 step 6 (add-handlers-and-events D8): fires the events of a command's <c>emits</c> after its write, inside its
/// transaction. For each event in order it builds the payload (<see cref="EventPayload"/>), then runs each subscriber of
/// <see cref="AppModel.SubscribersOf"/> in model order and applies its writes in order through the pipeline cores in a
/// nested scope (depth-first: a write's own events fire before the next write). The first refusal or refused write ends
/// the dispatch with one <c>subscriber</c> error; the emitting core then returns Invalid and the request's wrapper rolls
/// everything back. An extension failure, or events nested deeper than <see cref="MaxLevels"/>, throws
/// <see cref="ExtensionFailedException"/>.
/// </summary>
internal sealed class EventDispatcher(AppModel model, IExtensionInvoker? extensions)
{
    /// <summary>The deepest event level: the request's events are level 1 (event-subscribers "Nested events").</summary>
    public const int MaxLevels = 5;

    /// <summary>The error code of a subscriber's refusal or refused write.</summary>
    public const string SubscriberCode = "subscriber";

    /// <summary>
    /// Fires the events of <paramref name="command"/>'s <c>emits</c> (none when it is null), with source
    /// <paramref name="entity"/> and <paramref name="id"/>, fields from <paramref name="input"/> (the validated command
    /// input) first, then from <paramref name="written"/> (the record as written; for a delete, before it). Returns the
    /// errors that make the save Invalid; empty when every subscriber accepted and every write was Ok.
    /// </summary>
    public IReadOnlyList<FieldError> Fire(SaveScope scope, CommandDef? command, EntityDef entity, RecordKey id,
        IReadOnlyDictionary<string, object?> input, IReadOnlyDictionary<string, object?>? written)
    {
        if (command is null || command.Emits.Count == 0) return [];
        var level = scope.Depth + 1;
        foreach (var name in command.Emits)
        {
            var @event = model.FindEvent(name)
                ?? throw new InvalidOperationException($"Command {command.QualifiedName} emits {name}, which the model does not declare.");
            if (level > MaxLevels)
            {
                var chain = string.Join(" → ", scope.Events.Append(@event.QualifiedName));
                var subscriber = scope.Subscriber ?? command.QualifiedName;
                throw new ExtensionFailedException(subscriber,
                    InProcessInvoker.Failed(subscriber, $"events nest deeper than {MaxLevels} levels: {chain}"));
            }

            var subscribers = model.SubscribersOf(@event.QualifiedName);
            if (subscribers.Count > 0)
            {
                var invoker = extensions ?? throw new InvalidOperationException(
                    $"{@event.QualifiedName} has the subscriber {subscribers[0].Handler}, so the record and command services need an extension invoker (IExtensionInvoker); none was given.");

                var payload = EventPayload.Json(@event, entity, id, EventPayload.Values(@event, command, input, written));
                foreach (var subscriber in subscribers)
                {
                    var errors = Dispatch(scope, invoker, @event, subscriber.Handler, payload);
                    if (errors.Count > 0) return errors;
                }
            }

            // add-notifications D7: the rules of the event run after its subscribers, whether or not it has any.
            FireNotifications(scope, @event, entity, id, written);
        }
        return [];
    }

    /// <summary>Fires the notification rules of <paramref name="event"/> (model order) with the source record as written
    /// (for a delete, as it was before) and its id; a standalone service (no notification service) fires none.</summary>
    private void FireNotifications(SaveScope scope, EventDef @event, EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?>? written)
    {
        if (scope.Pipeline.Notifications is not { } notifications) return;
        var rules = model.NotificationsOnEvent(@event.QualifiedName);
        if (rules.Count == 0) return;
        var record = new Dictionary<string, object?>(written ?? new Dictionary<string, object?>(), StringComparer.Ordinal) { ["id"] = KeyValues.Raw(entity.Key, id) };
        foreach (var rule in rules) notifications.Fire(scope, rule, entity, id, record, null, null);
    }

    /// <summary>Invokes one subscriber and applies its writes in order; the first non-Ok write ends it.</summary>
    private IReadOnlyList<FieldError> Dispatch(SaveScope scope, IExtensionInvoker invoker, EventDef @event, string subscriber, JsonElement payload)
    {
        var outcome = invoker.InvokeAsync(subscriber, payload).GetAwaiter().GetResult();
        if (outcome.Failure is { } failure) throw new ExtensionFailedException(outcome.Contract, failure);
        if (outcome.Kind != SdkKind.EventHandler || outcome.Valid is null)
            throw Failed(subscriber, "the invoker returned no subscriber outcome.");
        if (outcome.Valid == false)
            return [new FieldError(null, SubscriberCode, outcome.Refusal ?? outcome.Errors.FirstOrDefault()?.Message ?? "")];

        foreach (var write in outcome.Writes)
        {
            // Trusted subscriber effects retain the root actor/commit/correlation and use its transaction.
            var nested = scope.Nested(@event.QualifiedName, subscriber).AsTrustedPlatform();
            switch (write)
            {
                case WriteRequest.Create create:
                {
                    var entity = model.FindEntity(create.Entity)
                        ?? throw Failed(subscriber, $"the subscriber created '{create.Entity}', which the model does not hold.");
                    var body = Body(subscriber, create.Entity, create.Values, entity.Field);
                    var result = scope.Pipeline.Create(nested, entity, body);
                    if (!result.IsOk)
                        return [Refused($"{subscriber} could not create {entity.Label.Text}: {Messages(result)}")];
                    break;
                }
                case WriteRequest.Run run:
                {
                    var command = model.Commands.FirstOrDefault(c => c.QualifiedName == run.Command);
                    if (command is null || command.Kind != CommandKind.Custom)
                        throw Failed(subscriber, $"the subscriber ran '{run.Command}', which is not a custom command of the model.");
                    var entity = model.FindEntity(command.Entity)
                        ?? throw new InvalidOperationException($"Command {command.QualifiedName} runs on {command.Entity}, which the model does not hold.");
                    var body = Body(subscriber, command.QualifiedName, run.Input, n => command.Input.FirstOrDefault(f => f.Name == n));
                    // The pipeline parses the key again as the target's key type (a key from the wire is typed by guessing);
                    // one that does not parse is a record that does not exist.
                    var result = scope.Pipeline.Run(nested, command, run.Key, body);
                    if (!result.IsOk)
                        return [Refused($"{subscriber} could not run {command.Label.Text} on {entity.Label.Text} {run.Key.Text}: {Messages(result)}")];
                    break;
                }
                default:
                    throw Failed(subscriber, $"the invoker returned an unknown write {write.GetType().Name}.");
            }
        }
        return [];
    }

    /// <summary>The effect values of a write as a data-API body: each JSON value read with its field's schema
    /// (<see cref="WireFormat.ReadEffect(FieldSchema, JsonElement)"/>: a reference as its id, read with the target's key type), then written as
    /// <see cref="BodyJson"/>. A value field is the whole nested object of its parts, each part read with its own kind
    /// (an unknown part is an extension failure); the pipeline then validates it with the field rules (errors at
    /// <c>billing.city</c>) and expands it into its part columns.</summary>
    private static JsonElement Body(string subscriber, string owner, IReadOnlyList<KeyValuePair<string, JsonElement>> values, Func<string, FieldDef?> field)
    {
        var body = new JsonObject();
        foreach (var (name, json) in values)
        {
            var f = field(name) ?? throw Failed(subscriber, $"the subscriber wrote '{name}', which '{owner}' does not have.");
            try
            {
                body[name] = f.Type == FieldType.Value ? ValueNode(subscriber, owner, f, json) : BodyJson.ToNode(WireFormat.ReadEffect(SchemaMap.Field(f), json));
            }
            catch (WireFormatException e)
            {
                throw Failed(subscriber, $"the subscriber's value for '{owner}.{name}' cannot be read: {e.Message}");
            }
        }
        return JsonSerializer.SerializeToElement(body);
    }

    private static JsonNode? ValueNode(string subscriber, string owner, FieldDef field, JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Null) return null;
        if (json.ValueKind != JsonValueKind.Object)
            throw new WireFormatException($"a value field takes an object of {field.ValueObject} parts, not {json.ValueKind}");
        var node = new JsonObject();
        foreach (var p in json.EnumerateObject())
        {
            var part = field.Part(p.Name)
                ?? throw Failed(subscriber, $"the subscriber wrote part '{p.Name}' of '{owner}.{field.Name}', which {field.ValueObject} does not have.");
            node[p.Name] = BodyJson.ToNode(WireFormat.ReadEffect(SchemaMap.Kind(part.Type), p.Value));
        }
        return node;
    }

    private static string Messages(WriteOutcome outcome) => string.Join(" ", outcome.Errors.Select(e => e.Message));

    private static FieldError Refused(string message) => new(null, SubscriberCode, message);

    private static ExtensionFailedException Failed(string subscriber, string message) =>
        new(subscriber, InProcessInvoker.Failed(subscriber, message));
}
