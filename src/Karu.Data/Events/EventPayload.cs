using System.Collections.Concurrent;
using System.Text.Json;
using Karu.Data.Records;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Events;

/// <summary>
/// The payload of a fired event (add-handlers-and-events D8, domain-events "Event payload at run time"): its qualified
/// name, the source entity and record key, and each declared field, filled from the command's input of that name when
/// the command declares one, else from the record as written (after the handler; for a delete, before it), null when
/// unset. Enum values are already strings. The result is the subscriber input of <see cref="EventRecord"/>.
/// </summary>
internal static class EventPayload
{
    private static readonly ConcurrentDictionary<EventDef, EntitySchema> Schemas = new(ReferenceEqualityComparer.Instance);

    /// <summary>The event's values, field by field in declaration order (input first, then <paramref name="written"/>).</summary>
    /// <exception cref="InvalidOperationException">A value does not fit its event field (the load rules of KARU924 make
    /// this unreachable for a valid model).</exception>
    public static Dictionary<string, object?> Values(EventDef @event, CommandDef? command, IReadOnlyDictionary<string, object?> input,
        IReadOnlyDictionary<string, object?>? written)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in @event.Fields)
        {
            object? value;
            if (command is not null && command.Input.Any(f => f.Name == field.Name))
                value = input.TryGetValue(field.Name, out var given) ? given : null;
            else
                value = written is not null && written.TryGetValue(field.Name, out var stored) ? stored : null;
            values[field.Name] = Fit(@event, field, value);
        }
        return values;
    }

    /// <summary>The event as an <see cref="EventRecord"/> with source <paramref name="entity"/> and the source key <paramref name="id"/>
    /// (<see cref="EventRecord.SourceKey"/>).</summary>
    public static EventRecord Record(EventDef @event, EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?> values) =>
        EventRecord.Create(Schemas.GetOrAdd(@event, SchemaMap.Event), entity.QualifiedName, id, values);

    /// <summary>The subscriber-input JSON of <see cref="Record"/>.</summary>
    public static JsonElement Json(EventDef @event, EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?> values) =>
        Record(@event, entity, id, values).ToJson();

    private static object? Fit(EventDef @event, EventFieldDef field, object? value)
    {
        var kind = SchemaMap.Kind(field.Type);
        // The data layer reads an int column as an int, but a value may arrive as a long; a ref never fills an event field.
        if (kind == FieldKind.Int && value is long l) value = checked((int)l);
        if (value is RefValue)
            throw new InvalidOperationException($"Event {@event.QualifiedName} field '{field.Name}' cannot be filled from a reference.");
        return WireFormat.TryConvert(kind, value, out var converted)
            ? converted
            : throw new InvalidOperationException(
                $"Event {@event.QualifiedName} field '{field.Name}' is {WireFormat.TypeName(kind)}, but its value is {value!.GetType().Name}.");
    }
}
