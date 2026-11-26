using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Karu.Shared;
using YamlDotNet.Core;

namespace Karu.Model.Rules;

/// <summary>
/// Collection keys and collection commands (add-collection-commands, ADR-0033). Runs right after
/// <see cref="FieldTypeExpansion"/>, so every child field is in its long form, and before every other rule:
/// <list type="bullet">
/// <item>KARU337: a collection's <c>key</c> names a required, non-computed field of the child of type ref, string, int,
/// enum or date (design D2);</item>
/// <item>KARU338: a command's <c>collection</c> block (design D3);</item>
/// <item>a valid collection command gets the derived <c>input</c> of design D4, in place: the key, the other writable
/// child fields (or those in <c>fields</c>), then <c>new&lt;Key&gt;</c> on change. Each input copies the child field's
/// constraints and carries the position of the child field, so later errors point at what the author wrote. The
/// command rules skip the input checks of a collection command, because the child's field rules already ran.</item>
/// </list>
/// A feature whose application file has YAML or schema errors is skipped.
/// </summary>
static class CollectionCommandRules
{
    static readonly string[] KeyTypes = ["string", "int", "enum", "date"];
    static readonly string[] MergeTypes = ["int", "decimal"];
    /// <summary>The keys of a child field that its derived input keeps (the per-field keys of an entity are dropped).</summary>
    static readonly string[] Copied = ["type", "ref", "required", "min", "max", "values", "precision", "scale", "default"];

    /// <summary>A collection with a valid key: the child's fields, its name and the feature that declares it.</summary>
    sealed record Keyed(string ChildName, string Feature, YMap Fields, string Key);

    public static void Apply(LoadedModel model)
    {
        var diags = model.Diagnostics;
        var features = model.Features
            .Where(f => f.App?.Root is YMap && !CommandRules.HasStructuralErrors(f.App.Path, diags))
            .Select(f => (Qualifier: Naming.PascalCase(f.Folder), Root: (YMap)f.App!.Root!)).ToList();

        // Pass 1: the collection keys (KARU337), keeping the valid ones by (qualified root, collection).
        var keyed = new Dictionary<(string Root, string Collection), Keyed?>();
        foreach (var (q, root) in features)
        {
            var entities = root["entities"] as YMap;
            foreach (var (rootName, rootNode) in entities?.Entries ?? [])
                foreach (var (collection, childNode) in ((rootNode as YMap)?["children"] as YMap)?.Entries ?? [])
                {
                    var childName = Local(ChildName(childNode), q);
                    var fields = childName is null ? null : (entities![childName] as YMap)?["fields"] as YMap;
                    var at = (childNode as YMap)?["key"] as YScalar;
                    if (at is null || fields is null || childName is null) { keyed[(q + "." + rootName.Value, collection.Value)] = null; continue; }
                    keyed[(q + "." + rootName.Value, collection.Value)] =
                        CheckKey(collection.Value, childName, fields, at, diags) ? new Keyed(childName, q, fields, at.Value) : null;
                }
        }

        // Pass 2: the commands (KARU338) and their derived input.
        foreach (var (q, root) in features)
            foreach (var (name, node) in (root["commands"] as YMap)?.Entries ?? [])
                if (node is YMap c && c.KeyOf("collection") is { } blockKey && c["collection"] is YMap block)
                    CheckCommand(features, keyed, q, name.Value, c, blockKey, block, diags);
    }

    static bool CheckKey(string collection, string child, YMap fields, YScalar at, List<Diagnostic> diags)
    {
        var ctx = $"collection '{collection}' has the key '{at.Value}'";
        if (fields[at.Value] is not { } node)
        {
            var s = ReferenceRules.Suggest(at.Value, fields.Entries.Select(e => e.Key.Value));
            return Fail(at, Codes.CollectionKey, $"{ctx}, but '{child}' has no field '{at.Value}'" + (s != null ? $"; did you mean '{s}'?" : ""), diags);
        }
        if (node is not YMap field) return false;   // reported by the schema check
        if (field["snapshot"] is YScalar copied)
            return Fail(at, Codes.SnapshotField, $"{ctx}, but '{at.Value}' is a snapshot of {copied.Value}; a key is a field the item is given", diags);
        var allowed = "a ref, string, int, enum or date field";
        if (field["value"] != null) return Fail(at, Codes.CollectionKey, $"{ctx}, but '{at.Value}' is a value field; a key is {allowed}", diags);
        if (field["computed"] != null) return Fail(at, Codes.CollectionKey, $"{ctx}, but '{at.Value}' is computed; a key is a field the item is given", diags);
        if (field["ref"] == null && !KeyTypes.Contains((field["type"] as YScalar)?.Value))
            return Fail(at, Codes.CollectionKey,
                $"{ctx}, but '{at.Value}' is a {(field["type"] as YScalar)?.Value ?? "?"} field; a key is {allowed}", diags);
        if (field["required"] is not YScalar { Value: "true" })
            return Fail(at, Codes.CollectionKey,
                $"{ctx}, but '{at.Value}' is optional; make it required, because every item needs a key", diags);
        return true;
    }

    static void CheckCommand(List<(string Qualifier, YMap Root)> features, Dictionary<(string, string), Keyed?> keyed, string q,
        string name, YMap c, YScalar blockKey, YMap block, List<Diagnostic> diags)
    {
        var ctx = $"command '{name}'";
        if (c["kind"] is YScalar kind)
        {
            diags.Add(Diagnostic.Error(blockKey, Codes.CollectionCommand,
                $"{ctx} has kind: {kind.Value}, and a standard command cannot edit a collection item; remove 'collection', or remove 'kind' to make a custom command"));
            return;
        }
        if (c["on"] is not YScalar on || block["name"] is not YScalar collection || block["action"] is not YScalar actionNode) return;
        var (target, entityName) = on.Value.Contains('.') ? (on.Value[..on.Value.IndexOf('.')], on.Value[(on.Value.IndexOf('.') + 1)..]) : (q, on.Value);
        var feature = features.FirstOrDefault(f => f.Qualifier == target).Root;
        if ((feature?["entities"] as YMap)?[entityName] is not YMap entity) return;   // reported by the command rules

        var collections = entity["children"] as YMap;
        if (collections?.KeyOf(collection.Value) == null)
        {
            var names = collections?.Entries.Select(e => e.Key.Value).ToList() ?? [];
            var s = ReferenceRules.Suggest(collection.Value, names);
            diags.Add(Diagnostic.Error(collection, Codes.CollectionCommand,
                $"{ctx} edits the collection '{collection.Value}', but '{entityName}' has " +
                (names.Count == 0 ? "no child collections" : $"no such collection" + (s != null ? $"; did you mean '{s}'?" : $". Collections: {string.Join(", ", names)}"))));
            return;
        }
        if ((collections[collection.Value] as YMap)?["key"] == null)
        {
            diags.Add(Diagnostic.Error(collection, Codes.CollectionCommand,
                $"{ctx} edits an item of '{collection.Value}', but the collection must declare a key to find it; write " +
                $"{collection.Value}: {{ entity: <child>, key: <field> }}"));
            return;
        }
        if (keyed.GetValueOrDefault((target + "." + entityName, collection.Value)) is not { } child) return;   // KARU337 already

        var ok = true;
        foreach (var k in new[] { "input", "sets", "transition", "idempotent" })
            if (c.KeyOf(k) is { } at)
                ok = Fail(at, Codes.CollectionCommand, k == "input"
                    ? $"{ctx} edits an item of '{collection.Value}' and takes its input from '{child.ChildName}'; remove 'input'"
                    : $"{ctx} edits an item of '{collection.Value}', so it cannot also declare '{k}'; remove '{k}', or use a separate command", diags);

        var action = actionNode.Value;
        var remove = action == "remove";
        var writable = child.Fields.Entries
            .Where(e => e.Value is YMap f && f["computed"] == null && f["value"] == null && !SnapshotRules.IsSnapshot(f) && e.Key.Value != child.Key)
            .Select(e => e.Key.Value).ToList();

        // fields: the child fields the command takes besides the key, in child declaration order.
        var taken = writable;
        if (block.KeyOf("fields") is { } fieldsKey)
        {
            if (remove) ok = Fail(fieldsKey, Codes.CollectionCommand, $"{ctx} removes an item, which needs the key only; remove 'fields'", diags);
            var listed = new HashSet<string>();
            foreach (var item in (block["fields"] as YSeq)?.Items.OfType<YScalar>() ?? [])
            {
                if (item.Value == child.Key)
                    ok = Fail(item, Codes.CollectionCommand, $"'{item.Value}' is the key of '{collection.Value}', which the command always takes; remove it from 'fields'", diags);
                else if (child.Fields[item.Value] is not YMap field)
                {
                    var s = ReferenceRules.Suggest(item.Value, writable);
                    ok = Fail(item, Codes.CollectionCommand, $"'{child.ChildName}' has no field '{item.Value}'" + (s != null ? $"; did you mean '{s}'?" : ""), diags);
                }
                else if (field["computed"] != null || field["value"] != null || SnapshotRules.IsSnapshot(field))
                    ok = Fail(item, Codes.CollectionCommand,
                        $"'{item.Value}' is {(field["computed"] != null ? "computed" : field["value"] != null ? "a value field" : "a snapshot")}, which a command input cannot set; remove it from 'fields'", diags);
                else listed.Add(item.Value);
            }
            taken = writable.Where(listed.Contains).ToList();
        }
        if (remove) taken = [];

        // merge: number fields of the item, summed into an existing item with the same key.
        if (block.KeyOf("merge") is { } mergeKey)
        {
            if (remove) ok = Fail(mergeKey, Codes.CollectionCommand, $"{ctx} removes an item; only add and change merge, so remove 'merge'", diags);
            else
                foreach (var (field, _) in (block["merge"] as YMap)?.Entries ?? [])
                {
                    var type = ((child.Fields[field.Value] as YMap)?["type"] as YScalar)?.Value;
                    if (field.Value == child.Key)
                        ok = Fail(field, Codes.CollectionCommand, $"'{field.Value}' is the key of '{collection.Value}', so it cannot be merged", diags);
                    else if (child.Fields[field.Value] is not YMap)
                        ok = Fail(field, Codes.CollectionCommand, $"'{child.ChildName}' has no field '{field.Value}' to merge", diags);
                    else if (!MergeTypes.Contains(type) || !writable.Contains(field.Value))
                        ok = Fail(field, Codes.CollectionCommand, $"'{field.Value}' is not an int or decimal field the command sets, so it cannot be summed", diags);
                    else if (!taken.Contains(field.Value))
                        ok = Fail(field, Codes.CollectionCommand, $"'{field.Value}' is not among the command's fields, so there is nothing to add; list it in 'fields'", diags);
                }
        }

        // Without a handler nothing fills a required child field the command does not take.
        if (!remove && c.KeyOf("handler") == null)
            foreach (var (field, node) in child.Fields.Entries)
            {
                if (field.Value == child.Key || taken.Contains(field.Value) || node is not YMap f) continue;
                // The platform fills a snapshot when the item is added (add-reference-snapshot design D8).
                if (f["required"] is not YScalar { Value: "true" } || f["default"] != null || f["computed"] != null || SnapshotRules.IsSnapshot(f)) continue;
                ok = Fail((YNode?)block.KeyOf("fields") ?? blockKey, Codes.CollectionCommand, f["value"] != null
                    ? $"'{field.Value}' is a required value field of '{child.ChildName}', which a command input cannot hold; add a handler that fills it"
                    : $"'{field.Value}' of '{child.ChildName}' is required, and {ctx} neither takes it nor has a handler to fill it; add it to 'fields', or add a handler", diags);
            }

        var newKey = action == "change" ? CollectionActionDef.NewKeyName(child.Key) : null;
        if (newKey != null && child.Fields.KeyOf(newKey) != null)
            ok = Fail(actionNode, Codes.CollectionCommand,
                $"{ctx} changes items of '{collection.Value}' and takes '{newKey}' to move an item to another key, but '{child.ChildName}' has a field '{newKey}'; rename that field", diags);

        if (!ok) return;
        var input = new YMap { File = blockKey.File, Line = blockKey.Line, Col = blockKey.Col };
        foreach (var field in (string[])[child.Key, .. taken])
        {
            var source = child.Fields.KeyOf(field)!;
            input.Entries.Add(new(Scalar(source, field), Copy((YMap)child.Fields[field]!, child.Feature, optional: false)));
        }
        if (newKey != null)
            input.Entries.Add(new(Scalar(actionNode, newKey), Copy((YMap)child.Fields[child.Key]!, child.Feature, optional: true)));
        c.Entries.Insert(c.Entries.FindIndex(e => e.Key == blockKey) + 1, new(Scalar(blockKey, "input"), input));
    }

    /// <summary>The input form of a child field: its constraints, a reference qualified with the child's feature (the
    /// command may belong to another feature), and for <paramref name="optional"/> no <c>required</c> or <c>default</c>.</summary>
    static YMap Copy(YMap field, string feature, bool optional)
    {
        var copy = new YMap { File = field.File, Line = field.Line, Col = field.Col };
        foreach (var (key, value) in field.Entries)
        {
            if (!Copied.Contains(key.Value) || optional && key.Value is "required" or "default") continue;
            copy.Entries.Add(new(key, key.Value == "ref" && value is YScalar r && !r.Value.Contains('.') ? Scalar(r, feature + "." + r.Value) : value));
        }
        return copy;
    }

    static bool Fail(YNode at, string code, string message, List<Diagnostic> diags)
    {
        diags.Add(Diagnostic.Error(at, code, message));
        return false;
    }

    static string? ChildName(YNode? node) => (node as YScalar ?? (node as YMap)?["entity"] as YScalar)?.Value;

    /// <summary>The entity name inside feature <paramref name="q"/>, or null for another feature's name.</summary>
    static string? Local(string? name, string q) =>
        name is null ? null : !name.Contains('.') ? name : name[..name.IndexOf('.')] == q ? name[(name.IndexOf('.') + 1)..] : null;

    static YScalar Scalar(YNode at, string value) =>
        new() { File = at.File, Line = at.Line, Col = at.Col, Value = value, Style = ScalarStyle.Plain };
}
