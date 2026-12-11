using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// The collection action of a custom command (add-collection-commands D5), run by <see cref="SavePipeline"/> after
/// availability:
/// <list type="number">
/// <item>the collection's <c>readonlyWhen</c> on the stored root refuses every action (409 <c>notAvailable</c> at the
/// collection), as it refuses a client update, before any other check, so a read-only collection never answers 422;</item>
/// <item>the stored live children are read and the item whose key equals the key input is found: <c>change</c> and
/// <c>remove</c> without a match are 422 <c>notFound</c>, <c>add</c> with a match and no <c>merge</c> 422
/// <c>duplicateKey</c>, both at the key input (a move to a key that is there, without <c>merge</c>, at <c>new&lt;Key&gt;</c>);</item>
/// <item>the new collection is built as a replace-semantics array (every stored child with its id and stored values,
/// then the action) and goes through <see cref="AggregateWriter.Validate"/> and <see cref="AggregateWriter.Check"/>
/// like a submitted collection. The touched item's errors on a field the command takes are reported at that input
/// (<c>quantity</c>); every other error keeps its <c>lines[n].field</c> path.</item>
/// </list>
/// </summary>
internal sealed class CollectionActionStep(SavePipeline pipeline)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string IdKey = "id";

    private AggregateWriter Aggregates => pipeline.Aggregates;

    /// <summary>
    /// Applies <paramref name="command"/>'s action to the root <paramref name="rootId"/> with the validated
    /// <paramref name="input"/>. Returns the refusal (NotAvailable or Invalid), or null with the validated
    /// <paramref name="plan"/> to write and the child rule errors in <paramref name="ruleErrors"/> (already at the inputs),
    /// which join the root's rule errors.
    /// </summary>
    public WriteOutcome? Run(SaveScope scope, CommandDef command, EntityDef root, RecordKey rootId, IReadOnlyDictionary<string, object?> input,
        out AggregatePlan plan, out List<FieldError> ruleErrors)
    {
        plan = AggregatePlan.Empty;
        ruleErrors = [];
        var action = command.Collection!;
        var (connection, tx) = (scope.Connection, scope.Transaction);
        var collection = root.Child(action.Collection)
            ?? throw new InvalidOperationException($"{root.QualifiedName} has no collection '{action.Collection}'.");
        var child = Aggregates.ChildOf(collection);
        var keyField = child.Field(action.Key)
            ?? throw new InvalidOperationException($"{child.QualifiedName} has no key field '{action.Key}'.");

        // 1. The collection's readonlyWhen.
        if (collection.ReadonlyWhen is { } condition && pipeline.Matches(connection, tx, root, rootId, condition))
        {
            var display = pipeline.Reader.Display(connection, tx, root, rootId);
            return WriteOutcome.Failed(WriteStatus.NotAvailable,
                [new FieldError(collection.Name, "notAvailable", $"{collection.Label.Text} of {root.Label.Text} {display} cannot be changed now.")]);
        }

        // 2. The stored items and the one with the key input.
        var stored = Aggregates.Read(connection, tx, collection, rootId);
        var items = stored.Select(r => ItemJson(child, r)).ToList();
        var key = input.GetValueOrDefault(action.Key);
        var match = stored.FindIndex(r => SameKey(keyField, r.GetValueOrDefault(action.Key), key));
        int? touched = null;
        var moved = false;
        switch (action.Action)
        {
            case CollectionAction.Add when match < 0:
                items.Add(NewItem(child, action, key, input));
                touched = items.Count - 1;
                break;
            case CollectionAction.Add when action.Merge.Count == 0:
                return Invalid(new FieldError(action.Key, "duplicateKey",
                    $"{keyField.Label.Text} {Aggregates.KeyText(scope, keyField, key)} is already in {collection.Label.Text}."));
            case CollectionAction.Add:
                Sum(child, action, items[match], stored[match], input);
                touched = match;
                break;
            case CollectionAction.Change or CollectionAction.Remove when match < 0:
                return Invalid(new FieldError(action.Key, "notFound",
                    $"{collection.Label.Text} has no {child.Label.Text} with {keyField.Label.Text} {Aggregates.KeyText(scope, keyField, key)}."));
            case CollectionAction.Remove:
                items.RemoveAt(match);
                break;
            case CollectionAction.Change:
                var newKey = input.GetValueOrDefault(action.NewKeyInput!);
                if (newKey is null || SameKey(keyField, newKey, key))
                {
                    foreach (var name in action.Fields) items[match][name] = Node(child.Field(name)!, input.GetValueOrDefault(name));
                    touched = match;
                    break;
                }
                var target = stored.FindIndex(r => SameKey(keyField, r.GetValueOrDefault(action.Key), newKey));
                if (target >= 0 && action.Merge.Count == 0)
                    return Invalid(new FieldError(action.NewKeyInput, "duplicateKey",
                        $"{keyField.Label.Text} {Aggregates.KeyText(scope, keyField, newKey)} is already in {collection.Label.Text}."));
                items.RemoveAt(match);
                if (target < 0)
                {
                    items.Add(NewItem(child, action, newKey, input));
                    touched = items.Count - 1;
                    moved = true;
                }
                else
                {
                    touched = target > match ? target - 1 : target;
                    Sum(child, action, items[touched.Value], stored[target], input);
                }
                break;
        }

        // 3. Validate, calculate and check the proposed collection as a submitted one.
        var array = new JsonArray([.. items]);
        var submission = new AggregateSubmission(JsonDocument.Parse("{}").RootElement,
            new Dictionary<string, JsonElement> { [collection.Name] = JsonSerializer.SerializeToElement(array) });
        var errors = new List<FieldError>();
        plan = Aggregates.Validate(scope, root, submission, rootId, errors, Unfilled(child, action));
        var inputs = command.Input.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        FieldError AtInput(FieldError e) => AtInputOf(e, collection.Name, touched, inputs, moved ? (action.Key, action.NewKeyInput!) : null);
        if (errors.Count > 0)
        {
            plan = AggregatePlan.Empty;
            return WriteOutcome.Failed(WriteStatus.Invalid, SavePipeline.InFieldOrder(command.Input, errors.Select(AtInput).ToList(), root.Children));
        }
        ruleErrors = Aggregates.Check(scope, plan).Select(AtInput).ToList();
        return null;
    }

    /// <summary>
    /// The write-time check of a collection command whose <c>fields:</c> leaves required child fields to its handler (D5):
    /// when <paramref name="written"/> still holds the action's own collection plan (the handler did not replace it), every
    /// item must have a value for each of them. A missing one is the handler's fault (<see cref="ExtensionFailedException"/>).
    /// </summary>
    public void EnsureFilled(CommandDef command, AggregatePlan actionPlan, AggregatePlan written)
    {
        if (command.Collection is not { } action || actionPlan.Collections.Count == 0) return;
        var cp = actionPlan.Collections[0];
        if (!written.Collections.Contains(cp)) return;
        var unfilled = Unfilled(cp.Child, action);
        foreach (var item in cp.Items)
            foreach (var name in unfilled)
            {
                if (item.Values.TryGetValue(name, out var value) && value is not null) continue;
                var message = $"{cp.Child.Field(name)!.Label.Text} of {cp.Collection.Name}[{item.Index.ToString(Inv)}] is required, " +
                    $"and {command.Label.Text} does not take it; its handler must fill it with SetChildren(\"{cp.Collection.Name}\", ...).";
                if (command.Handler is not { } handler)
                    throw new InvalidOperationException($"{command.QualifiedName}: {message} The command has no handler, which the model check refuses.");
                throw new ExtensionFailedException(handler, Karu.Extensions.InProcessInvoker.Failed(handler, message));
            }
    }

    /// <summary>The required child fields without a default that an add or change does not take (the key and
    /// <c>fields:</c> aside): a new item leaves them unset for the handler.</summary>
    private static IReadOnlySet<string> Unfilled(EntityDef child, CollectionActionDef action) =>
        action.Action == CollectionAction.Remove ? new HashSet<string>()
        : Writable(child).Where(f => f.Required && f.Default is null && f.Name != action.Key && !action.Fields.Contains(f.Name))
            .Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>An error of the touched item <c>lines[t].quantity</c> at the input <c>quantity</c> when the command takes
    /// that field (the key of a moved item at the new-key input); every other error as it is.</summary>
    private static FieldError AtInputOf(FieldError error, string collection, int? touched, IReadOnlySet<string> inputs,
        (string Key, string NewKey)? moved)
    {
        if (touched is not { } t || error.Field is not { } path) return error;
        var prefix = $"{collection}[{t.ToString(Inv)}].";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return error;
        var rest = path[prefix.Length..];
        var head = rest.Split('.')[0];
        if (moved is { } m && head == m.Key) return error with { Field = m.NewKey + rest[head.Length..] };
        return inputs.Contains(head) ? error with { Field = rest } : error;
    }

    /// <summary>A stored child as a replace-semantics item: its id and its writable fields in the data API's JSON forms
    /// (a reference as its id).</summary>
    private static JsonObject ItemJson(EntityDef child, Record record)
    {
        // A composite child has no id: its key parts are among its writable fields, and the item is found by them (add-composite-keys D5).
        var item = new JsonObject();
        if (child.Key.Parts.Count == 1) item[IdKey] = KeyValues.ToJsonNode(KeyValues.KeyOf(child.Key, record[child.Id.Name]!));
        foreach (var field in Writable(child))
            item[field.Name] = Node(field, record.GetValueOrDefault(field.Name));
        return item;
    }

    /// <summary>A new item: the key, then the fields the command takes, from the input.</summary>
    private static JsonObject NewItem(EntityDef child, CollectionActionDef action, object? key, IReadOnlyDictionary<string, object?> input)
    {
        var item = new JsonObject { [action.Key] = Node(child.Field(action.Key)!, key) };
        foreach (var name in action.Fields) item[name] = Node(child.Field(name)!, input.GetValueOrDefault(name));
        return item;
    }

    /// <summary>Adds each <c>merge</c> field of the input to the item's stored value (an empty one counts as zero). A sum
    /// out of the field's range is refused by the field rules in the validation that follows.</summary>
    private static void Sum(EntityDef child, CollectionActionDef action, JsonObject item, Record stored, IReadOnlyDictionary<string, object?> input)
    {
        foreach (var name in action.Merge)
        {
            var field = child.Field(name)!;
            var (was, added) = (stored.GetValueOrDefault(name), input.GetValueOrDefault(name));
            item[name] = field.Type == FieldType.Int
                ? JsonValue.Create(Convert.ToInt64(was ?? 0, Inv) + Convert.ToInt64(added ?? 0, Inv))
                : JsonValue.Create((Convert.ToDecimal(was ?? 0m, Inv) + Convert.ToDecimal(added ?? 0m, Inv)).ToString(Inv));
        }
    }

    /// <summary>A value in the JSON form <see cref="FieldRules"/> reads: a reference as its id, a decimal as exact text,
    /// anything else as the data API writes it.</summary>
    private static JsonNode? Node(FieldDef field, object? value) => value switch
    {
        null => null,
        RefValue r => KeyValues.ToJsonNode(r.Id),
        _ when field.Type == FieldType.Ref && SavePipeline.RefKey(field, value) is { } key => KeyValues.ToJsonNode(key),
        decimal d => JsonValue.Create(d.ToString(Inv)),
        _ => JsonSerializer.SerializeToNode(RecordJson.Format(field, value)),
    };

    /// <summary>True when two key values are equal in storage form (a reference by its id).</summary>
    private bool SameKey(FieldDef key, object? a, object? b) =>
        Equals(pipeline.Dialect.Values.ToDb(key, a is RefValue ra ? ra.Id : a), pipeline.Dialect.Values.ToDb(key, b is RefValue rb ? rb.Id : b));

    /// <summary>The child fields a client may send: not the owner, not computed, not read-only, not a platform field.</summary>
    internal static IEnumerable<FieldDef> Writable(EntityDef child) =>
        child.Fields.Where(f => !f.IsPlatform && !f.IsComputed && !f.ReadOnly && f != child.OwnerField);

    private static WriteOutcome Invalid(FieldError error) => WriteOutcome.Failed(WriteStatus.Invalid, [error]);
}
