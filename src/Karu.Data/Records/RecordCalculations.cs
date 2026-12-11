using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karu.Data.Dialect;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// The calculation steps of the save pipeline and of reads (add-extension-sdk D8 step 3, D9), shared by
/// <see cref="RecordService"/> and <c>CommandService</c>. Values in and out are typed as <see cref="Record"/> values:
/// the id a <see cref="long"/> (absent or null before the first save), a reference a <see cref="RefValue"/>, the other
/// types as <see cref="FieldRules"/> returns them, a value field a <see cref="ValueRecord"/> of its typed parts or null (the
/// contract sees a nested object; a child's contracts get the child record without its owner, see <see cref="SchemaMap.Entity"/>). A proposed record is built by <see cref="RecordService"/>
/// (<c>ProposedForCreate</c>, <c>ProposedForUpdate</c>, <c>ProposedForCommand</c>).
/// <para>Each calculation gets a record that holds only the non-computed fields (forCalculation, D5), its wire-format
/// result is read with <see cref="WireFormat.Read"/> and checked against the field with
/// <see cref="FieldRules.ValidateFields"/> on a one-field body. An <c>InvocationResult.Failure</c>, an unreadable result
/// or a misfit throws <see cref="ExtensionFailedException"/>.</para>
/// </summary>
internal sealed class RecordCalculations(IExtensionInvoker? extensions, AppModel? model = null)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly ConcurrentDictionary<EntityDef, EntitySchema> _schemas = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<CommandDef, EntitySchema> _inputs = new(ReferenceEqualityComparer.Instance);

    /// <summary>True when the entity has computed fields, stored or not, and so needs an invoker.</summary>
    public static bool HasComputed(EntityDef entity) => entity.Fields.Any(f => f.IsComputed);

    /// <summary>True when the entity has a stored computed field (calculated on every save).</summary>
    public static bool HasStored(EntityDef entity) => entity.Fields.Any(f => f is { IsComputed: true, Stored: true });

    /// <summary>True when the entity has a computed field that is not stored (calculated on every read).</summary>
    public static bool HasNotStored(EntityDef entity) => entity.Fields.Any(f => f is { IsComputed: true, Stored: false });

    /// <summary>Throws <see cref="InvalidOperationException"/> when <paramref name="entity"/> has computed fields or
    /// rules, or <paramref name="rules"/> (the rules of the save, e.g. a command's) is not empty, or the save runs the
    /// command handler <paramref name="handler"/> (add-handlers-and-events D7 step 4), or the events it emits have
    /// <paramref name="subscribers"/> (D8), and no invoker was given (D8: on first use).</summary>
    public void Require(EntityDef entity, IReadOnlyList<string>? rules = null, string? handler = null,
        IReadOnlyList<SubscriberDef>? subscribers = null)
    {
        if (extensions is not null) return;
        if (HasComputed(entity))
            throw new InvalidOperationException(
                $"{entity.QualifiedName} has computed fields, so the record and command services need an extension invoker (IExtensionInvoker); none was given.");
        if (entity.Rules.Count > 0 || rules is { Count: > 0 })
            throw new InvalidOperationException(
                $"{entity.QualifiedName} has rules, so the record and command services need an extension invoker (IExtensionInvoker); none was given.");
        if (handler is not null)
            throw new InvalidOperationException(
                $"{entity.QualifiedName} has the command handler {handler}, so the record and command services need an extension invoker (IExtensionInvoker); none was given.");
        if (subscribers is { Count: > 0 } && subscribers[0] is var first)
            throw new InvalidOperationException(
                $"{first.Event} has the subscriber {first.Handler}, so the record and command services need an extension invoker (IExtensionInvoker); none was given.");
    }

    /// <summary>
    /// D8 step 3: the value of every stored computed field of <paramref name="entity"/>, in declaration order, calculated
    /// from <paramref name="proposed"/> (computed values in it are ignored). Keys are field names; values are typed and
    /// fit their fields. Empty when the entity has no stored computed field (no invoker call).
    /// </summary>
    public Dictionary<string, object?> Stored(EntityDef entity, IReadOnlyDictionary<string, object?> proposed) =>
        Calculate(entity, proposed, stored: true);

    /// <summary>
    /// D9: the value of every computed field of <paramref name="entity"/> that is not stored, in declaration order,
    /// calculated from <paramref name="record"/> (computed values in it are ignored). Empty when it has none.
    /// </summary>
    public Dictionary<string, object?> NotStored(EntityDef entity, IReadOnlyDictionary<string, object?> record) =>
        Calculate(entity, record, stored: false);

    /// <summary>D9 read: overwrites the computed fields that are not stored of a record read from the database with their
    /// calculated values. No invoker call when the entity has none.</summary>
    public void FillNotStored(EntityDef entity, Record record)
    {
        if (!HasNotStored(entity)) return;
        foreach (var (name, value) in NotStored(entity, record)) record[name] = value;
    }

    /// <summary>
    /// D8 step 4 (rules, group 8): the record as it would be stored, with every computed field freshly calculated: the
    /// stored ones from <paramref name="stored"/> (the result of <see cref="Stored"/> on the same proposed record), the
    /// ones that are not stored calculated now. The result is the <see cref="EntityRecord"/> rules receive
    /// (<c>forCalculation</c> false).
    /// </summary>
    public EntityRecord ForRules(EntityDef entity, IReadOnlyDictionary<string, object?> proposed, IReadOnlyDictionary<string, object?> stored)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in proposed) values[name] = value;
        foreach (var (name, value) in stored) values[name] = value;
        foreach (var (name, value) in NotStored(entity, proposed)) values[name] = value;
        return ToEntityRecord(entity, values, forCalculation: false);
    }

    /// <summary>The SDK record of <paramref name="values"/>: keys the schema lacks (the platform <c>deletedAt</c>) are
    /// left out, and with <paramref name="forCalculation"/> so are computed fields. A collection the values hold as
    /// <see cref="ChildRecords"/> becomes the record's children (add-handler-child-collections), each child as
    /// <see cref="ForRules"/> builds it; a calculation's record never holds collections.</summary>
    public EntityRecord ToEntityRecord(EntityDef entity, IReadOnlyDictionary<string, object?> values, bool forCalculation)
    {
        var schema = Schema(entity);
        var sdk = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in schema.Fields)
        {
            if (forCalculation && field.IsComputed) continue;
            if (!values.TryGetValue(field.Name, out var value)) continue;
            sdk[field.Name] = ToSdk(entity.QualifiedName, field, value);
        }
        if (!forCalculation)
            foreach (var name in schema.Collections.Keys)
                if (values.TryGetValue(name, out var value) && value is ChildRecords children)
                    sdk[name] = children.Items.Select(item => ForRules(children.Entity, item, new Dictionary<string, object?>())).ToList();
        return EntityRecord.Create(schema, sdk, forCalculation);
    }

    /// <summary>
    /// add-handlers-and-events D7 step 4a: the input record of <paramref name="command"/>'s handler, named by the
    /// command's qualified name (<see cref="SchemaMap.CommandInput"/>), holding the validated input
    /// <paramref name="values"/> (a reference as a <see cref="RefValue"/>); empty for an explicit standard command.
    /// </summary>
    public EntityRecord InputRecord(CommandDef command, IReadOnlyDictionary<string, object?> values)
    {
        var schema = _inputs.GetOrAdd(command, SchemaMap.CommandInput);
        var sdk = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in schema.Fields)
            if (values.TryGetValue(field.Name, out var value))
                sdk[field.Name] = ToSdk(command.QualifiedName, field, value);
        return EntityRecord.Create(schema, sdk);
    }

    private Dictionary<string, object?> Calculate(EntityDef entity, IReadOnlyDictionary<string, object?> record, bool stored)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        var fields = entity.Fields.Where(f => f.IsComputed && f.Stored == stored).ToList();
        if (fields.Count == 0) return result;
        Require(entity);

        var input = ToEntityRecord(entity, record, forCalculation: true).ToJson();
        foreach (var field in fields)
            result[field.Name] = Invoke(entity, field, input);
        return result;
    }

    private object? Invoke(EntityDef entity, FieldDef field, JsonElement input)
    {
        var contract = field.Computed!;
        var outcome = extensions!.InvokeAsync(contract, input).GetAwaiter().GetResult();
        if (outcome.Failure is { } failure) throw new ExtensionFailedException(outcome.Contract, failure);
        if (outcome.Value is not { } json)
            throw Failed(contract, "the invoker returned no calculation value.");

        object? value;
        try
        {
            value = WireFormat.Read(SchemaMap.Kind(field.Type), json);
        }
        catch (WireFormatException e)
        {
            throw Failed(contract, $"the result for {entity.QualifiedName}.{field.Name} cannot be read: {e.Message}");
        }
        return value is null ? null : Fit(entity, field, contract, value);
    }

    /// <summary>D8 step 3 fit check: <see cref="FieldRules.ValidateFields"/> on a one-field body, with a copy of the field
    /// that is neither read-only nor computed (the real field would only report <c>readOnly</c>).</summary>
    private static object? Fit(EntityDef entity, FieldDef field, string contract, object value)
    {
        var check = new FieldDef(field.Name, field.Type, field.Column, field.Label,
            min: field.Min, max: field.Max, enumValues: field.EnumValues, enumLabels: field.EnumLabels,
            precision: field.Precision, scale: field.Scale, target: field.Target);
        var body = new JsonObject { [field.Name] = ToNode(value) };
        var validation = FieldRules.ValidateFields([check], JsonSerializer.SerializeToElement(body), entity.Label.Text);
        if (!validation.IsValid)
            throw Failed(contract, $"the result {Text(value)} does not fit {entity.QualifiedName}.{field.Name}: " +
                string.Join(" ", validation.Errors.Select(e => e.Message)));
        return validation.Values[field.Name];
    }

    private static ExtensionFailedException Failed(string contract, string message) =>
        new(contract, InProcessInvoker.Failed(contract, message));

    /// <summary>A typed value as the data-API JSON that <see cref="FieldRules"/> accepts for the same type (decimals as
    /// exact invariant text, so a misfit scale is seen, not rounded).</summary>
    private static JsonNode? ToNode(object value) => value switch
    {
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        decimal d => JsonValue.Create(d.ToString(Inv)),
        DateOnly d => JsonValue.Create(d.ToString(StorageValues.DateFormat, Inv)),
        DateTime dt => JsonValue.Create(dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", Inv)),
        _ => throw new NotSupportedException(value.GetType().Name),
    };

    /// <summary>A <see cref="Record"/> value as the SDK value of its field (<see cref="RefValue"/> becomes
    /// <see cref="RecordRef"/>).</summary>
    private static object? ToSdk(string owner, FieldSchema field, object? value) => (field.Kind, value) switch
    {
        (_, null) => null,
        // The raw id of a uuid or string key is its canonical text; the SDK record holds it as a RecordKey (add-record-keys D8).
        (FieldKind.Id, string text) when field.Key != RecordKeyPartType.Integer && RecordKey.TryParse(text, field.Key, out var key) => key,
        (FieldKind.Ref, RefValue r) => ToRecordRef(r),
        (FieldKind.Ref, _) => throw new InvalidOperationException(
            $"{owner}.{field.Name}: a reference must be resolved to its display text before a calculation, rule or handler sees it."),
        (FieldKind.Int, long l) => checked((int)l),
        (FieldKind.Value, IReadOnlyDictionary<string, object?> parts) => ToSdkParts(owner, field, parts),
        _ => value,
    };

    private static RecordRef ToRecordRef(RefValue r)
    {
        RecordKey key = r.Id;
        return new RecordRef(key, r.Display);
    }

    /// <summary>The parts of a value field's <see cref="ValueRecord"/> as SDK values keyed by part name, so the contract sees
    /// the nested object (a part int read as a long becomes an int, as for a field).</summary>
    private static Dictionary<string, object?> ToSdkParts(string owner, FieldSchema field, IReadOnlyDictionary<string, object?> parts)
    {
        var result = new Dictionary<string, object?>(parts.Count, StringComparer.Ordinal);
        foreach (var (name, part) in parts)
            result[name] = field.Part(name) is { } schema ? ToSdk($"{owner}.{field.Name}", schema, part) : part;
        return result;
    }

    private EntitySchema Schema(EntityDef entity) =>
        _schemas.GetOrAdd(entity, e => model is null ? SchemaMap.Entity(e) : SchemaMap.Entity(e, model));

    private static string Text(object value) => Convert.ToString(value, Inv) ?? "";
}
