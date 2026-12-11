using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Karu.Data.Audit;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>The live children of one collection of a root, as read: a member of a root <see cref="Record"/> under the
/// collection's name. <see cref="Entity"/> is the child entity, which <see cref="RecordJson"/> needs to format the items.</summary>
public sealed record ChildRecords(EntityDef Entity, IReadOnlyList<Record> Items);

/// <summary>A root's request body split into the root's own fields and the collections it carries.</summary>
internal sealed record AggregateSubmission(JsonElement RootBody, IReadOnlyDictionary<string, JsonElement> Collections)
{
    public static AggregateSubmission Plain(JsonElement body) => new(body, new Dictionary<string, JsonElement>());
}

/// <summary>One validated item of a submitted collection.</summary>
internal sealed class ChildItem(int index, RecordKey? id, Dictionary<string, object?> values)
{
    /// <summary>Position in the submitted array.</summary>
    public int Index { get; } = index;

    /// <summary>The key of the live child this item updates; null for an item that creates one. A composite child's key has one
    /// part per key field, the owner's included (add-composite-keys D5).</summary>
    public RecordKey? Id { get; } = id;

    /// <summary>The validated values by field name (a value field as a <see cref="ValueRecord"/> or null).</summary>
    public Dictionary<string, object?> Values { get; } = values;

    /// <summary>The write values in storage form (value fields expanded to parts, stored calculations added); set by
    /// <see cref="AggregateWriter.Check"/>.</summary>
    public Dictionary<string, object?> Stored { get; set; } = [];

    /// <summary>The stored snapshot values of a stored item whose reference does not change (add-reference-snapshot D3):
    /// what its rules and the handler see, never written again.</summary>
    public Dictionary<string, object?> Kept { get; } = new(StringComparer.Ordinal);

    /// <summary>The references this item sets or changes, whose snapshots <see cref="AggregateWriter.Validate"/> copies.</summary>
    internal List<FieldDef> Copy { get; } = [];

    /// <summary>The snapshot values trusted code sent for this item, kept instead of the copy.</summary>
    internal Dictionary<string, object?> Trusted { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>What a submitted collection asks for: the validated items, and for an update the live children it omits.</summary>
internal sealed class CollectionPlan(ChildCollectionDef collection, EntityDef child)
{
    public ChildCollectionDef Collection { get; } = collection;
    public EntityDef Child { get; } = child;
    public List<ChildItem> Items { get; } = [];

    /// <summary>The ids of the live children of the stored root, in id order (empty on create).</summary>
    public List<RecordKey> ExistingIds { get; } = [];

    /// <summary>The live children the submitted array leaves out; they are soft-deleted.</summary>
    public List<RecordKey> Removed { get; } = [];
}

/// <summary>The collections a root write carries; <see cref="Empty"/> when it carries none (nothing to do).</summary>
internal sealed class AggregatePlan
{
    public static AggregatePlan Empty { get; } = new();
    public List<CollectionPlan> Collections { get; } = [];
}

/// <summary>
/// Child collections inside the root's save (add-children-and-value-objects D5, D6), used by
/// <see cref="SavePipeline.Create"/> and <see cref="SavePipeline.Update"/>:
/// <list type="number">
/// <item><see cref="Split"/> separates the collection arrays from the root's own fields;</item>
/// <item><see cref="Validate"/> checks every item (field rules, references, ids) and collects errors at
/// <c>addresses[1].address.city</c> style paths;</item>
/// <item><see cref="Check"/> runs each child's stored calculations and rules (a child's contracts get the child record,
/// without the owner);</item>
/// <item><see cref="Write"/> writes after the root: soft-delete of omitted children, updates, then inserts in array order.</item>
/// </list>
/// A write error returns to the core, which returns Invalid so the root's wrapper rolls everything back.
/// </summary>
internal sealed class AggregateWriter(SavePipeline pipeline)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string IdKey = "id";

    private AppModel Model => pipeline.Model;
    private IDialectProvider Dialect => pipeline.Dialect;

    /// <summary>Moves the collection keys of <paramref name="body"/> out of the root's own body, so the root's field
    /// rules do not call them unknown fields. A body that is not an object, or a root without collections, is returned as is.</summary>
    public AggregateSubmission Split(EntityDef root, JsonElement body)
    {
        if (root.Children.Count == 0 || body.ValueKind != JsonValueKind.Object) return AggregateSubmission.Plain(body);
        var collections = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var own = new JsonObject();
        foreach (var property in body.EnumerateObject())
        {
            if (root.Child(property.Name) is not null) collections[property.Name] = property.Value;
            else own[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        }
        return collections.Count == 0 ? AggregateSubmission.Plain(body) : new(JsonSerializer.SerializeToElement(own), collections);
    }

    /// <summary>
    /// Checks every submitted collection and adds its field errors (code <c>type</c>, <c>readOnly</c>, <c>notFound</c>,
    /// <c>duplicateChild</c>, <c>reference</c>, <c>duplicateKey</c> and the field rule codes) to <paramref name="errors"/>, in collection
    /// order, items in array order, each item's fields in field order. <paramref name="rootId"/> is the stored root of an
    /// update (its live children are loaded; an item <c>id</c> must be one of them) and null on create (an item
    /// <c>id</c> is <c>readOnly</c>). A collection with a <c>key</c> refuses an otherwise valid item whose key value an
    /// earlier item has, with <c>duplicateKey</c> at <c>lines[1].product</c> (add-collection-commands D2), so every save
    /// path that proposes the collection checks it.
    /// </summary>
    /// <param name="optional">Child fields not refused as <c>required</c> when an item leaves them out (the fields a
    /// collection command's <c>fields:</c> leaves to its handler, add-collection-commands D5); null for none.</param>
    /// <param name="unavailable">When given, receives the <c>refWhen</c> refusals (add-reference-snapshot D6) instead of
    /// <paramref name="errors"/>: a handler's replaced collection answers them as 422 <c>reference</c>, while its other item
    /// errors are a handler failure.</param>
    /// <param name="trusted">True for a handler's replaced collection: the items are trusted code's, like those of a
    /// trusted platform scope, and may carry snapshot values (add-reference-snapshot D4).</param>
    /// <remarks>Snapshots (add-reference-snapshot D3): a new item, or one whose reference differs from the stored item's,
    /// gets the snapshot values of that reference (one read per reference and collection), or the values trusted code
    /// sent; a stored item that keeps its reference carries its stored values in <see cref="ChildItem.Kept"/>.</remarks>
    public AggregatePlan Validate(SaveScope scope, EntityDef root, AggregateSubmission submission, RecordKey? rootId, List<FieldError> errors,
        IReadOnlySet<string>? optional = null, List<FieldError>? unavailable = null, bool trusted = false)
    {
        trusted |= scope.PlatformOrigin is not null;
        if (submission.Collections.Count == 0) return AggregatePlan.Empty;
        var plan = new AggregatePlan();
        foreach (var collection in root.Children)
        {
            if (!submission.Collections.TryGetValue(collection.Name, out var json)) continue;
            var child = ChildOf(collection);
            pipeline.Calculations.Require(child);
            var cp = new CollectionPlan(collection, child);
            plan.Collections.Add(cp);
            if (json.ValueKind != JsonValueKind.Array)
            {
                errors.Add(new(collection.Name, "type", $"{collection.Label.Text} must be a list of records."));
                continue;
            }

            if (rootId is { } owner) cp.ExistingIds.AddRange(LiveIds(scope, child, owner));
            var existing = cp.ExistingIds.ToHashSet();
            // The stored items, to tell which references an item changes (add-reference-snapshot D3, D6).
            var storedItems = rootId is { } r && SavePipeline.NeedsBefore(child)
                ? Read(scope.Connection, scope.Transaction, collection, r).ToDictionary(x => ChildKey(child, x, r))
                : null;
            var seen = new HashSet<RecordKey>();
            var seenParts = new HashSet<string>(StringComparer.Ordinal);
            var composite = child.Key.Parts.Count > 1;
            var fields = child.Fields.Where(f => f != child.OwnerField).ToList();
            var keyField = collection.Key is { } keyName ? child.Field(keyName) : null;
            var keys = new Dictionary<object, int>();
            var index = 0;
            foreach (var item in json.EnumerateArray())
            {
                var path = $"{collection.Name}[{index}]";
                var itemErrors = new List<FieldError>();
                RecordKey? itemId = null;
                var body = item;
                if (item.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(new(path, "type", $"Each item of {collection.Label.Text} must be an object of {child.Label.Text} fields."));
                    index++;
                    continue;
                }
                // A composite child has no id: it is found by its full key below, after its fields are validated.
                if (composite) { }
                else if (rootId is not null && item.TryGetProperty(IdKey, out var idJson) && idJson.ValueKind != JsonValueKind.Null)
                {
                    body = Without(item, IdKey);
                    if (!KeyValues.TryRead(idJson, child.Key, out var parsed))
                        itemErrors.Add(new(IdKey, "type", $"Id must be the id of a record ({KindText(child.Key.Type)})."));
                    else if (!existing.Contains(parsed))
                        itemErrors.Add(new(IdKey, "notFound",
                            $"{child.Label.Text} {parsed.Text} is not one of this {root.Label.Text}'s {collection.Label.Text}."));
                    else if (!seen.Add(parsed))
                        itemErrors.Add(new(IdKey, "duplicateChild", $"{child.Label.Text} {parsed.Text} is listed twice."));
                    else itemId = parsed;
                }
                else if (rootId is not null && item.TryGetProperty(IdKey, out _)) body = Without(item, IdKey);

                var trustedErrors = new List<FieldError>();
                var sent = trusted ? pipeline.TakeSnapshots(child, ref body, trustedErrors) : new Dictionary<string, object?>();
                var validation = FieldRules.ValidateFields(fields, body, child.Label.Text);
                if (composite && rootId is { } keyOwner && CompositeItemKey(child, validation.Values, keyOwner, validation.Errors) is { } fullKey && existing.Contains(fullKey))
                    itemId = fullKey;
                if (itemId is null) validation = SavePipeline.WithDefaults(child, body, validation);
                var fieldErrors = validation.Errors.Where(e => !(e.Code == "required" && e.Field is { } f && optional?.Contains(f) == true)).ToList();
                fieldErrors.AddRange(trustedErrors);
                var before = itemId is { } storedId ? storedItems?.GetValueOrDefault(storedId) : null;
                var refused = unavailable is null ? null : new List<FieldError>();
                pipeline.CheckUnique(scope, child, validation.Values, itemId, fieldErrors);
                pipeline.CheckReferences(scope, child, validation.Values, fieldErrors,
                    itemId is null ? null : before ?? (IReadOnlyDictionary<string, object?>)EmptyRecord, refused);
                unavailable?.AddRange(refused!.Select(e => e with { Field = $"{path}.{e.Field}" }));
                var copy = Snapshots(child, itemId is null ? null : before ?? (IReadOnlyDictionary<string, object?>)EmptyRecord, validation.Values, sent,
                    out var kept, fieldErrors);
                // The same key twice in one array (a composite child's key is the owner plus the other parts).
                if (composite && fieldErrors.Count == 0 && OtherPartsText(child, validation.Values) is { } partsText && !seenParts.Add(partsText))
                    fieldErrors.Add(new FieldError(child.Key.Parts[^1].Name, "duplicateChild", $"{child.Label.Text} {partsText} is listed twice."));
                if (composite && itemId is { } listed) seen.Add(listed);
                // The collection key (add-collection-commands D2): the later of two items with one key value is refused.
                if (keyField is not null && fieldErrors.Count == 0 && validation.Values.TryGetValue(keyField.Name, out var key)
                    && Dialect.Values.ToDb(keyField, key) is { } stored && !keys.TryAdd(stored, index))
                    fieldErrors.Add(new FieldError(keyField.Name, "duplicateKey",
                        $"{keyField.Label.Text} {KeyText(scope, keyField, key)} is listed twice in {collection.Label.Text}; " +
                        $"{collection.Name}[{keys[stored].ToString(Inv)}] has it already."));
                itemErrors.AddRange(SavePipeline.InFieldOrder(fields, fieldErrors));
                if (itemErrors.Count > 0)
                    errors.AddRange(itemErrors.Select(e => e with { Field = e.Field is { } f ? $"{path}.{f}" : path }));
                else
                {
                    var valid = new ChildItem(index, itemId, validation.Values.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal))
                    { Trusted = sent };
                    valid.Copy.AddRange(copy);
                    foreach (var (name, value) in kept) valid.Kept[name] = value;
                    cp.Items.Add(valid);
                }
                index++;
            }
            cp.Removed.AddRange(cp.ExistingIds.Where(i => !seen.Contains(i)));
            // Deletes are disabled on a mapped aggregate (add-storage-mapping D8): a child cannot leave through an update.
            if (cp.Removed.Count > 0 && !child.DeleteAllowed)
                errors.Add(new(collection.Name, "deleteDisabled", $"{child.Label.Text} rows cannot be removed."));
            CopySnapshots(scope, cp);
        }
        return plan;
    }

    /// <summary>
    /// The references of a child item with snapshots that the write sets or changes (against <paramref name="before"/>,
    /// the stored item; null for a new item). For each reference that does not change, its snapshots' stored values go to
    /// <paramref name="kept"/>, and a value trusted code sent for one of them must equal the stored value, else it is a
    /// <c>readOnly</c> error.
    /// </summary>
    private List<FieldDef> Snapshots(EntityDef child, IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?> values,
        IReadOnlyDictionary<string, object?> sent, out Dictionary<string, object?> kept, List<FieldError> errors)
    {
        kept = new Dictionary<string, object?>(StringComparer.Ordinal);
        var copy = new List<FieldDef>();
        if (!SnapshotReader.Has(child)) return copy;
        foreach (var reference in child.Fields.Where(f => f.Type == FieldType.Ref && f != child.OwnerField))
        {
            var snapshots = SnapshotReader.Of(child, reference);
            if (snapshots.Count == 0) continue;
            if (SavePipeline.ChangedValue(reference, before, values.GetValueOrDefault(reference.Name)))
            {
                copy.Add(reference);
                continue;
            }
            foreach (var s in snapshots)
            {
                var stored = before?.GetValueOrDefault(s.Name);
                kept[s.Name] = stored;
                if (sent.TryGetValue(s.Name, out var given) && !pipeline.SameStored(child, s, given, stored))
                    errors.Add(new FieldError(s.Name, "readOnly", SavePipeline.Unchanged(s, reference)));
            }
        }
        return copy;
    }

    /// <summary>The snapshot values of the items of <paramref name="cp"/> that set or change a reference: per reference,
    /// one read of the targets of every such item, then each item's values (a trusted value wins; a null reference copies
    /// null).</summary>
    private void CopySnapshots(SaveScope scope, CollectionPlan cp)
    {
        var child = cp.Child;
        foreach (var reference in child.Fields.Where(f => f.Type == FieldType.Ref && cp.Items.Any(i => i.Copy.Contains(f))))
        {
            var items = cp.Items.Where(i => i.Copy.Contains(reference)).ToList();
            var ids = items.Select(i => SavePipeline.RefKey(reference, i.Values.GetValueOrDefault(reference.Name))).OfType<RecordKey>().Distinct().ToList();
            var read = pipeline.Snapshots.Read(scope.Connection, scope.Transaction, child, reference, ids);
            foreach (var item in items)
            {
                var copied = SavePipeline.RefKey(reference, item.Values.GetValueOrDefault(reference.Name)) is { } id ? read.GetValueOrDefault(id) : null;
                foreach (var s in SnapshotReader.Of(child, reference))
                    item.Values[s.Name] = item.Trusted.TryGetValue(s.Name, out var given) ? given : copied?.GetValueOrDefault(s.Name);
            }
        }
    }

    /// <summary>
    /// Each valid item's storage values, its stored calculations, then the rules of its entity, on the child record
    /// without the owner. Returns the <c>rule</c> errors at <c>addresses[1]</c> (no field) or <c>addresses[1].field</c>,
    /// collections in declaration order, items in array order.
    /// </summary>
    public List<FieldError> Check(SaveScope scope, AggregatePlan plan)
    {
        var errors = new List<FieldError>();
        foreach (var cp in plan.Collections)
        foreach (var item in cp.Items)
        {
            var child = cp.Child;
            item.Stored = pipeline.Expand(child, item.Values);
            if (!RecordCalculations.HasStored(child) && child.Rules.Count == 0) continue;

            var proposed = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (child.Key.Parts.Count == 1) proposed[child.Id.Name] = item.Id is { } itemKey ? KeyValues.Raw(child.Key, itemKey) : null;
            foreach (var (name, value) in item.Values) proposed[name] = value;
            foreach (var (name, value) in item.Kept) proposed[name] = value;
            foreach (var field in child.Fields.Where(f => f.Type == FieldType.Ref && f != child.OwnerField))
                if (proposed.TryGetValue(field.Name, out var value) && value is not RefValue && SavePipeline.RefKey(field, value) is { } refId)
                {
                    var target = Target(field);
                    proposed[field.Name] = new RefValue(refId, pipeline.Reader.Display(scope.Connection, scope.Transaction, target, refId));
                }

            var calculated = pipeline.Calculations.Stored(child, proposed);
            foreach (var (name, value) in calculated)
            {
                proposed[name] = value;
                item.Stored[name] = Dialect.Values.ToDb(child.Field(name)!, value);
            }
            if (child.Rules.Count == 0) continue;
            var path = $"{cp.Collection.Name}[{item.Index}]";
            foreach (var e in pipeline.Rules.Check(child.Rules, pipeline.Calculations.ForRules(child, proposed, calculated)))
                errors.Add(e with { Field = e.Field is { } f ? $"{path}.{f}" : path });
        }
        return errors;
    }

    /// <summary>
    /// Writes the collections of a saved root <paramref name="rootId"/>: per collection the soft-delete of omitted
    /// children (one <c>deleted_at</c> for the save), the updates, then the inserts in array order with the owner id.
    /// Returns null, or the <c>unique</c> error at <c>addresses[1].field</c> (the caller must return at once, as the
    /// transaction may be aborted).
    /// </summary>
    /// <param name="audit">When not null (audit is on), receives one <see cref="ChildAudit"/> per child written: omitted
    /// children as <c>Deleted</c>, updated ones with changes (an unchanged child gets none), new ones as <c>Created</c>.</param>
    public IReadOnlyList<FieldError>? Write(SaveScope scope, AggregatePlan plan, RecordKey rootId, List<ChildAudit>? audit = null)
    {
        if (plan.Collections.Count == 0) return null;
        var (connection, tx) = (scope.Connection, scope.Transaction);
        var now = DateTime.UtcNow;
        var deletedAt = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        foreach (var cp in plan.Collections)
        {
            var child = cp.Child;
            foreach (var removed in cp.Removed)
            {
                try { DeleteRow(scope, child, removed, deletedAt); }
                catch (DbException ex) when (Dialect.Errors.TryMapForeignKey(ex))
                {
                    return [new FieldError(cp.Collection.Name, "referenced", SavePipeline.ReferencedOutside)];
                }
                audit?.Add(new ChildAudit(child, removed, AuditActions.Deleted, []));
            }
            foreach (var item in cp.Items.Where(i => i.Id is not null))
            {
                // A composite child's key parts are in its values but never written again (the key is its identity).
                var written = child.Key.Parts.Count == 1 ? item.Stored
                    : item.Stored.Where(kv => !child.Key.Parts.Any(p => p.Column == kv.Key || p.Name == kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                if (written.Count == 0) continue;
                var before = audit is null ? null : pipeline.Reader.Read(connection, tx, child, item.Id!);
                var update = Dialect.Writes.Update(child, item.Id!, written);
                if (!TryWrite(child, () => connection.Execute(update.Sql, RecordReader.Params(update), tx), out _, out var field))
                    return [Unique(cp, item, field!)];
                if (audit is not null && pipeline.Audits.ForChange(child, before, written) is { Count: > 0 } changes)
                    audit.Add(new ChildAudit(child, item.Id!, AuditActions.Updated, changes));
            }
            foreach (var item in cp.Items.Where(i => i.Id is null))
            {
                var values = new Dictionary<string, object?>(item.Stored, StringComparer.Ordinal)
                {
                    [child.OwnerField!.Name] = Dialect.Values.ToDb(child.OwnerField, rootId),
                };
                var insert = Dialect.Writes.Insert(child, values);
                if (!TryWrite(child, () => connection.ExecuteScalar(insert.Sql, RecordReader.Params(insert), tx), out var newId, out var field))
                    return [Unique(cp, item, field!)];
                var createdKey = child.Key.Parts.Count > 1
                    ? CompositeItemKey(child, item.Values, rootId, null) ?? throw new InvalidOperationException($"{child.QualifiedName}: an item has no full key.")
                    : KeyValues.KeyOf(child.Key, child.Key.Type == KeyType.Int ? Convert.ToInt64(newId, Inv) : Dialect.Values.FromDb(child.Id, newId)!);
                audit?.Add(new ChildAudit(child, createdKey, AuditActions.Created, pipeline.Audits.ForCreate(child, item.Stored)));
            }
        }
        return null;
    }

    /// <summary>
    /// The collection <c>readonlyWhen</c> check of an update (D5): for the first collection (declaration order) whose
    /// condition holds on the stored root <paramref name="rootId"/> and whose submitted array differs from the stored live
    /// children, a <c>notAvailable</c> error at the collection; otherwise null. "Differs" means a removed child, an item
    /// without id, an item whose writable field values differ from the stored child's (compared in storage form), or an
    /// item or collection error already collected for it (the array cannot be unchanged). A collection absent from the
    /// body is not in the plan and never refused.
    /// </summary>
    public FieldError? ReadOnlyRefusal(SaveScope scope, EntityDef root, RecordKey rootId, AggregatePlan plan,
        IReadOnlyList<FieldError> errors)
    {
        foreach (var cp in plan.Collections)
        {
            if (cp.Collection.ReadonlyWhen is not { } condition) continue;
            var name = cp.Collection.Name;
            var differs = cp.Removed.Count > 0
                || errors.Any(e => e.Field is { } f && (f == name || f.StartsWith(name + "[", StringComparison.Ordinal)))
                || cp.Items.Any(i => i.Id is null)
                || ItemsChanged(scope, cp, rootId);
            if (!differs || !pipeline.Matches(scope.Connection, scope.Transaction, root, rootId, condition)) continue;
            var display = pipeline.Reader.Display(scope.Connection, scope.Transaction, root, rootId);
            return new FieldError(name, "notAvailable", $"{cp.Collection.Label.Text} of {root.Label.Text} {display} cannot be changed now.");
        }
        return null;
    }

    private bool ItemsChanged(SaveScope scope, CollectionPlan cp, RecordKey rootId)
    {
        var stored = Read(scope.Connection, scope.Transaction, cp.Collection, rootId)
            .ToDictionary(r => ChildKey(cp.Child, r, rootId));
        var writable = cp.Child.Fields.Where(f => !f.IsPlatform && !f.IsComputed && !f.ReadOnly).ToList();
        foreach (var item in cp.Items)
        {
            if (!stored.TryGetValue(item.Id!, out var record)) return true;
            var was = new Dictionary<string, object?>(StringComparer.Ordinal);
            var now = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var field in writable)
            {
                was[field.Name] = record.TryGetValue(field.Name, out var v) ? (v is RefValue r ? KeyValues.ToJson(r.Id) : v) : null;
                now[field.Name] = item.Values.TryGetValue(field.Name, out var w) ? w : null;
            }
            var (a, b) = (pipeline.Expand(cp.Child, was), pipeline.Expand(cp.Child, now));
            if (a.Count != b.Count || a.Any(kv => !b.TryGetValue(kv.Key, out var other) || !Equals(kv.Value, other))) return true;
        }
        return false;
    }

    /// <summary>Removes one child row by its own delete strategy (add-storage-mapping D10): soft (the platform column, or the
    /// mapped timestamp or flag column) with <paramref name="deletedAt"/>, or a hard DELETE.</summary>
    private void DeleteRow(SaveScope scope, EntityDef child, RecordKey id, DateTime deletedAt)
    {
        var sql = child.HasDeletedAt || child.SoftDelete.IsSoft
            ? Dialect.Writes.SoftDelete(child, id, pipeline.SoftDeleteValue(child, deletedAt))
            : Dialect.Writes.HardDelete(child, id);
        scope.Connection.Execute(sql.Sql, RecordReader.Params(sql), scope.Transaction);
    }

    /// <summary>The cascade of a root delete (D5): every live child of every collection of <paramref name="root"/> gets
    /// <paramref name="deletedAt"/>, the root's own value, after the root row (a hard delete runs it before the root row);
    /// children already deleted are untouched. Each child uses its own strategy and column.</summary>
    public List<(EntityDef Entity, RecordKey Id)> Cascade(SaveScope scope, EntityDef root, RecordKey rootId, DateTime deletedAt)
    {
        var deleted = new List<(EntityDef, RecordKey)>();
        foreach (var collection in root.Children)
        {
            var child = ChildOf(collection);
            foreach (var id in LiveIds(scope, child, rootId))
            {
                DeleteRow(scope, child, id, deletedAt);
                deleted.Add((child, id));
            }
        }
        return deleted;
    }

    /// <summary>The live children of the root <paramref name="rootId"/> in collection <paramref name="collection"/>,
    /// ordered by id, read in <paramref name="tx"/> when given; each record is as <see cref="RecordReader.Read"/> returns it
    /// but without the owner key. Nothing is calculated here.</summary>
    public List<Record> Read(DbConnection connection, DbTransaction? tx, ChildCollectionDef collection, RecordKey rootId)
    {
        var child = ChildOf(collection);
        var records = new List<Record>();
        foreach (var id in LiveIds(connection, tx, child, rootId))
        {
            var record = pipeline.Reader.Read(connection, tx, child, id);
            if (record is null) continue;
            record.Remove(child.OwnerField!.Name);
            records.Add(record);
        }
        return records;
    }

    /// <summary>
    /// The collections a command handler's record carries (add-handler-child-collections): for each collection of
    /// <paramref name="root"/>, the items <paramref name="plan"/> submits (each with its id, null for a new item, and its
    /// validated values, references resolved to their display text), otherwise the stored live children of
    /// <paramref name="rootId"/> (none on create). For a collection command the plan is the collection with the action
    /// applied (add-collection-commands D6): merged and changed items with their new values, no removed item, and a new
    /// item without the fields the command leaves to its handler.
    /// </summary>
    public Dictionary<string, ChildRecords> ForHandler(SaveScope scope, EntityDef root, AggregatePlan plan, RecordKey? rootId)
    {
        var result = new Dictionary<string, ChildRecords>(StringComparer.Ordinal);
        foreach (var collection in root.Children)
        {
            var child = ChildOf(collection);
            if (plan.Collections.FirstOrDefault(c => c.Collection.Name == collection.Name) is { } submitted)
            {
                var items = new List<Record>();
                foreach (var item in submitted.Items)
                {
                    var record = new Record();
                    if (child.Key.Parts.Count == 1) record[child.Id.Name] = item.Id is { } itemKey ? KeyValues.Raw(child.Key, itemKey) : null;
                    foreach (var (name, value) in item.Values)
                        record[name] = child.Field(name) is { Type: FieldType.Ref } field && value is not RefValue && SavePipeline.RefKey(field, value) is { } refId
                            ? new RefValue(refId, pipeline.Reader.Display(scope.Connection, scope.Transaction, Target(field), refId))
                            : value;
                    foreach (var (name, value) in item.Kept) record[name] = value;
                    items.Add(record);
                }
                result[collection.Name] = new ChildRecords(child, items);
            }
            else result[collection.Name] = new ChildRecords(child, rootId is { } id ? Read(scope.Connection, scope.Transaction, collection, id) : []);
        }
        return result;
    }

    /// <summary><paramref name="plan"/> with each collection of <paramref name="replaced"/> in place of its own (a handler's
    /// collection change wins over the submitted array). Neither plan is changed.</summary>
    public static AggregatePlan Merge(AggregatePlan plan, AggregatePlan replaced)
    {
        if (replaced.Collections.Count == 0) return plan;
        var merged = new AggregatePlan();
        merged.Collections.AddRange(plan.Collections.Where(c => replaced.Collections.All(r => r.Collection.Name != c.Collection.Name)));
        merged.Collections.AddRange(replaced.Collections);
        return merged;
    }

    /// <summary>The child entity of <paramref name="collection"/>.</summary>
    public EntityDef ChildOf(ChildCollectionDef collection) =>
        Model.FindEntity(collection.Entity)
        ?? throw new InvalidOperationException($"Unknown child entity '{collection.Entity}'.");

    private List<RecordKey> LiveIds(SaveScope scope, EntityDef child, RecordKey ownerId) =>
        LiveIds(scope.Connection, scope.Transaction, child, ownerId);

    private List<RecordKey> LiveIds(DbConnection connection, DbTransaction? tx, EntityDef child, RecordKey ownerId)
    {
        var compiled = Dialect.QueryCompiler.Compile(ChildQueries.LiveIdsOfKey(child, ownerId, Dialect.Values));
        var rows = RecordReader.Query(connection, compiled.Data, tx);
        if (child.Key.Parts.Count > 1)
            return rows.Select(row => KeyValues.KeyOf(child.Key, child.Key.Parts
                .Select((part, i) => (part.Name, Value: (object?)PartValue(part, child.Key.PartTypes[i], row[compiled.Select[i].OutputName]!)))
                .ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal))).ToList();
        return rows
            .Select(row => row[compiled.Select[0].OutputName]!)
            .Select(raw => KeyValues.KeyOf(child.Key, child.Key.Type == KeyType.Int ? Convert.ToInt64(raw, Inv) : Dialect.Values.FromDb(child.Id, raw)!))
            .ToList();
    }

    /// <summary>A key part read from a row as the raw value <see cref="KeyValues"/> takes: a whole number for an integer part, else the canonical text.</summary>
    private object PartValue(FieldDef part, KeyType type, object raw) =>
        type == KeyType.Int ? Convert.ToInt64(raw, Inv) : Dialect.Values.FromDb(part, raw)!;

    /// <summary>The key of a stored child <paramref name="record"/> (as <see cref="Read"/> returns it, owner removed): its id, or for a
    /// composite child every key part, the owner's from <paramref name="ownerId"/>.</summary>
    private static RecordKey ChildKey(EntityDef child, Record record, RecordKey ownerId)
    {
        if (child.Key.Parts.Count == 1) return KeyValues.KeyOf(child.Key, record[child.Id.Name]!);
        var owner = child.OwnerField!;
        var values = new Dictionary<string, object?>(record, StringComparer.Ordinal) { [owner.Name] = KeyValues.Raw(owner.Target!.KeyType, ownerId) };
        return SavePipeline.CompositeKey(child, values);
    }

    /// <summary>The full key of a submitted item of a composite child: the owner part from <paramref name="ownerId"/>, every other
    /// part from <paramref name="values"/>. Null when a part has no value or has <paramref name="errors"/>.</summary>
    private static RecordKey? CompositeItemKey(EntityDef child, IReadOnlyDictionary<string, object?> values, RecordKey ownerId, IReadOnlyList<FieldError>? errors)
    {
        var owner = child.OwnerField!;
        var row = new Dictionary<string, object?>(values, StringComparer.Ordinal) { [owner.Name] = KeyValues.Raw(owner.Target!.KeyType, ownerId) };
        foreach (var part in child.Key.Parts)
            if (!row.TryGetValue(part.Name, out var v) || v is null || errors?.Any(e => e.Field == part.Name) == true) return null;
        try { return SavePipeline.CompositeKey(child, row); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>The text of a composite item's key parts other than the owner, for finding one listed twice; null without a full set.</summary>
    private static string? OtherPartsText(EntityDef child, IReadOnlyDictionary<string, object?> values)
    {
        var texts = new List<string>();
        for (var i = 0; i < child.Key.Parts.Count; i++)
        {
            var part = child.Key.Parts[i];
            if (part.Name == child.OwnerField!.Name) continue;
            if (!values.TryGetValue(part.Name, out var v) || v is null) return null;
            var raw = part.Type == FieldType.Ref ? SavePipeline.RefKey(part, v) is { } k ? KeyValues.Raw(part.Target!.KeyType, k) : null : v;
            if (raw is null) return null;
            try { texts.Add(KeyValues.KeyOf(child.Key.PartTypes[i], raw).Text); }
            catch (ArgumentException) { return null; }
        }
        return string.Join(",", texts);
    }

    /// <summary>The kind of id an item's <c>id</c> must be, as the type message names it.</summary>
    private static string KindText(KeyType type) => type switch
    {
        KeyType.Uuid => "a lowercase uuid as text",
        KeyType.String => "text",
        _ => "a whole number",
    };

    private static readonly IReadOnlyDictionary<string, object?> EmptyRecord = new Dictionary<string, object?>();

    /// <summary>A key value as a message shows it: a reference by its target's display text, anything else as text.</summary>
    internal string KeyText(SaveScope scope, FieldDef key, object? value) =>
        value is RefValue r ? r.Display
        : key.Type == FieldType.Ref && SavePipeline.RefKey(key, value) is { } id ? pipeline.Reader.Display(scope.Connection, scope.Transaction, Target(key), id)
        : RecordReader.Text(value) ?? "";

    private EntityDef Target(FieldDef reference) =>
        Model.FindEntity(reference.Target!.QualifiedName)
        ?? throw new InvalidOperationException($"Unknown entity '{reference.Target.QualifiedName}'.");

    /// <summary>Runs one write statement; a unique violation gives the violating field name and false.</summary>
    private bool TryWrite<T>(EntityDef child, Func<T> statement, out T result, out string? field)
    {
        try
        {
            result = statement();
            field = null;
            return true;
        }
        catch (DbException ex) when (Dialect.Errors.TryMapUnique(ex, child) is { } name)
        {
            result = default!;
            field = name;
            return false;
        }
    }

    private static FieldError Unique(CollectionPlan cp, ChildItem item, string field)
    {
        var label = cp.Child.Field(field)?.Label.Text ?? field;
        return new FieldError($"{cp.Collection.Name}[{item.Index}].{field}", "unique", $"{label} is already used.");
    }

    private static JsonElement Without(JsonElement item, string name)
    {
        var copy = new JsonObject();
        foreach (var property in item.EnumerateObject())
            if (property.Name != name) copy[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        return JsonSerializer.SerializeToElement(copy);
    }
}
