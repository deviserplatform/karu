using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// The outcome of a command handler (immutable): valid with zero or more changes to fields of its own record, or invalid
/// with one or more errors on such fields or on no field. A failed result has no changes.
/// <para>Change values are string, int, decimal, bool, <see cref="DateOnly"/>, <see cref="DateTime"/> (UTC), a
/// reference as <see cref="long"/>, <see cref="RecordKey"/> or <see cref="RecordRef"/> (its key is used), an enum as string, or null. The invoker
/// checks each change against the record's schema.</para>
/// <para>A command handler on an aggregate root may also replace a child collection with <see cref="SetChildren"/>, with
/// the replace semantics of the data API's save: an item with an <c>id</c> updates that live child, an item without one
/// adds a child, and a live child the items leave out is deleted.</para>
/// </summary>
public sealed class HandlerResult
{
    HandlerResult(IReadOnlyList<KeyValuePair<string, object?>> changes, IReadOnlyList<RuleError> errors,
        IReadOnlyList<KeyValuePair<string, IReadOnlyList<IReadOnlyDictionary<string, object?>>>>? collections = null)
    {
        Changes = changes;
        Errors = errors;
        CollectionChanges = collections ?? [];
    }

    /// <summary>Valid, with no changes.</summary>
    public static HandlerResult Ok { get; } = new([], []);

    /// <summary>A new valid result that replaces the child collection <paramref name="collection"/> of the record with
    /// <paramref name="items"/>, in order: each item the child's field values by name (as for <see cref="Set"/>), plus
    /// <c>id</c> to update a live child. Children left out are deleted; an empty sequence deletes them all. Setting a
    /// collection again replaces its items and keeps its first position. Throws <see cref="InvalidOperationException"/>
    /// on a failed result.</summary>
    public HandlerResult SetChildren(string collection, IEnumerable<IReadOnlyDictionary<string, object?>> items)
    {
        ArgumentException.ThrowIfNullOrEmpty(collection);
        ArgumentNullException.ThrowIfNull(items);
        if (!Valid) throw new InvalidOperationException("A failed handler result has no changes.");
        var copy = items.Select(item => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>(
            item ?? throw new ArgumentException("A child item is not null.", nameof(items)), StringComparer.Ordinal)).ToArray();
        var collections = CollectionChanges.ToList();
        var i = collections.FindIndex(c => c.Key == collection);
        if (i >= 0) collections[i] = new(collection, copy);
        else collections.Add(new(collection, copy));
        return new(Changes, [], collections.AsReadOnly());
    }

    /// <summary>A new valid result with <paramref name="field"/> set to <paramref name="value"/>. Setting a field again
    /// replaces its value and keeps its first position. Throws <see cref="InvalidOperationException"/> on a failed
    /// result.</summary>
    public HandlerResult Set(string field, object? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        if (!Valid) throw new InvalidOperationException("A failed handler result has no changes.");
        var changes = Changes.ToList();
        var i = changes.FindIndex(c => c.Key == field);
        if (i >= 0) changes[i] = new(field, value);
        else changes.Add(new(field, value));
        return new(changes.AsReadOnly(), [], CollectionChanges);
    }

    /// <summary>Invalid, with one error on <paramref name="field"/>, or on the whole record when it is null.</summary>
    public static HandlerResult Fail(string? field, string message) => new([], [new RuleError(field, message)]);

    /// <summary>Invalid, with these errors (at least one), in this order.</summary>
    public static HandlerResult Fail(params RuleError[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Length == 0) throw new ArgumentException("A failed handler result needs at least one error.", nameof(errors));
        if (errors.Any(e => e is null)) throw new ArgumentNullException(nameof(errors));
        return new([], errors.ToArray());
    }

    /// <summary>True when there are no errors.</summary>
    public bool Valid => Errors.Count == 0;

    /// <summary>The changes in the order of their first <see cref="Set"/>; empty on a failed result.</summary>
    public IReadOnlyList<KeyValuePair<string, object?>> Changes { get; }

    /// <summary>The collections replaced with <see cref="SetChildren"/>, in the order of their first call, each with its
    /// items; empty on a failed result.</summary>
    public IReadOnlyList<KeyValuePair<string, IReadOnlyList<IReadOnlyDictionary<string, object?>>>> CollectionChanges { get; }

    /// <summary>The errors in order; empty on a valid result.</summary>
    public IReadOnlyList<RuleError> Errors { get; }
}

/// <summary>The wire form of a handler's collection change (<see cref="HandlerResult.SetChildren"/>): a JSON array of
/// objects, each the child's field values as effects (a reference as its id) plus an optional <c>id</c>. It travels in an
/// invocation result's <c>changes</c> under the collection's name.</summary>
public static class ChildEffects
{
    /// <summary>The items as a JSON array, or false with the reason (<paramref name="problem"/>): an unknown or computed
    /// field, a value that does not fit its field, or an id that is not a positive whole number.</summary>
    public static bool TryWrite(EntitySchema child, IReadOnlyList<IReadOnlyDictionary<string, object?>> items, out JsonElement json, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(items);
        json = default;
        problem = null;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions))
        {
            writer.WriteStartArray();
            for (var index = 0; index < items.Count; index++)
            {
                writer.WriteStartObject();
                foreach (var (name, value) in items[index])
                {
                    var field = child.Find(name);
                    if (field is null) { problem = $"item {index} sets '{name}', which '{child.QualifiedName}' does not have."; return false; }
                    if (field.IsComputed) { problem = $"item {index} sets '{name}', which is computed."; return false; }
                    if (field.Kind == FieldKind.Id && field.Key != RecordKeyPartType.Integer)
                    {
                        if (value is null) continue;
                        if (!WireFormat.TryEffectJson(field, value, out var keyed))
                        { problem = $"item {index} has the id {value}, which is not the key of a record."; return false; }
                        writer.WritePropertyName(name);
                        keyed.WriteTo(writer);
                        continue;
                    }
                    if (field.Kind == FieldKind.Id)
                    {
                        if (value is null) continue;
                        if (value is not (long or int) || Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture) <= 0)
                        { problem = $"item {index} has the id {value}, which is not the id of a record."; return false; }
                        writer.WriteNumber(name, Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture));
                        continue;
                    }
                    if (!WireFormat.TryEffectJson(field, value, out var effect))
                    { problem = $"item {index} sets '{name}' to {Grammar.A(value!.GetType().Name)}, but '{name}' is {WireFormat.TypeName(field.Kind)}."; return false; }
                    writer.WritePropertyName(name);
                    effect.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        using var doc = JsonDocument.Parse(buffer.ToArray());
        json = doc.RootElement.Clone();
        return true;
    }

    /// <summary>Reads the wire form back as typed values (see <see cref="WireFormat.ReadEffect(FieldSchema, JsonElement)"/>;
    /// the id as a <see cref="long"/>, or a <see cref="RecordKey"/> for a uuid or string key). Throws <see cref="WireFormatException"/> on another shape.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Read(EntitySchema child, JsonElement json)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (json.ValueKind != JsonValueKind.Array) throw new WireFormatException($"a collection change of {child.QualifiedName} must be a JSON array, not {json.ValueKind}");
        var items = new List<IReadOnlyDictionary<string, object?>>();
        foreach (var item in json.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new WireFormatException($"an item of a {child.QualifiedName} collection change must be a JSON object");
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var p in item.EnumerateObject())
            {
                var field = child.Find(p.Name) ?? throw new UnknownFieldException(child.QualifiedName, p.Name, child.Fields.Select(f => f.Name));
                values[p.Name] = field.Kind == FieldKind.Id && field.Key == RecordKeyPartType.Integer ? p.Value.GetInt64() : WireFormat.ReadEffect(field, p.Value);
            }
            items.Add(values);
        }
        return items;
    }
}
