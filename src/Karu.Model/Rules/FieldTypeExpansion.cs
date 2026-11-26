using System.Globalization;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Karu.Shared;
using YamlDotNet.Core;

namespace Karu.Model.Rules;

/// <summary>Named field types and the short field syntax (add-field-types, ADR-0030). Runs before every other model
/// rule and rewrites each short field (<c>Name</c>, <c>Name?</c>) and each <c>type: &lt;Name&gt;</c> field of entities,
/// command inputs and value-object parts into its long form, in place. Every later rule, the metamodel builder,
/// migration snapshots and UI metadata therefore see long-form fields only (design D5). Created keys and values carry
/// the position of the node they came from, so later errors still point at what the author wrote.</summary>
static class FieldTypeExpansion
{
    /// <summary>The keys a named type may hold, in the order they are copied into a field.</summary>
    static readonly string[] Facets = ["type", "min", "max", "values", "precision", "scale", "default"];
    /// <summary>The keys a type fixes for every field that uses it (design D2).</summary>
    static readonly string[] Fixed = ["values", "precision", "scale"];

    public static void Apply(LoadedModel model, IReadOnlyList<DialectLimits> limits)
    {
        var diags = model.Diagnostics;
        var features = model.Features.Where(f => f.App?.Root is YMap)
            .Select(f => (Qualifier: Naming.PascalCase(f.Folder), Root: (YMap)f.App!.Root!)).ToList();
        var entities = new HashSet<string>(StringComparer.Ordinal);
        var valueObjects = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (q, root) in features)
        {
            foreach (var (key, _) in Entries(root["entities"])) entities.Add(q + "." + key.Value);
            foreach (var (key, _) in Entries(root["valueObjects"])) valueObjects.Add(q + "." + key.Value);
        }

        // A type with an error maps to null, so its fields are left for that one error (no follow-ups).
        YMap? Checked(YScalar key, YNode node)
        {
            // An unreadable type has been reported by the schema check.
            if (node is not YMap body || body["type"] is not YScalar) return null;
            var found = new List<Diagnostic>();
            FieldRules.Check(key, body, limits, found);
            diags.AddRange(found);
            return found.Any(d => d.Severity == Severity.Error) ? null : body;
        }

        // The application types of app.yaml (add-model-format design D5), used by every feature by their bare name.
        var appTypes = new Dictionary<string, YMap?>(StringComparer.Ordinal);
        if (model.Manifest?.Root is YMap manifest)
            foreach (var (key, node) in Entries(manifest["types"]))
                if (!appTypes.ContainsKey(key.Value)) appTypes[key.Value] = Checked(key, node);

        // The feature types.
        var types = new Dictionary<string, YMap?>(StringComparer.Ordinal);
        foreach (var (q, root) in features)
            foreach (var (key, node) in Entries(root["types"]))
            {
                var name = q + "." + key.Value;
                if (types.ContainsKey(name)) continue; // a duplicate key has been reported by the reader
                if (entities.Contains(name) || valueObjects.Contains(name))
                {
                    diags.Add(Diagnostic.Error(key, Codes.TypeNameClash,
                        $"type '{key.Value}' has the name of {(entities.Contains(name) ? "an entity" : "a value object")} of feature '{q}', " +
                        $"so a short field '{key.Value}' could mean either; rename the type"));
                    types[name] = null;
                    continue;
                }
                types[name] = Checked(key, node);
            }

        // A feature type, entity or value object named like an application type is refused at the feature's
        // declaration, so a bare name never means two things (design D5).
        foreach (var (q, root) in features)
            foreach (var (section, kind) in new[] { ("types", "type"), ("entities", "entity"), ("valueObjects", "value object") })
                foreach (var (key, _) in Entries(root[section]))
                    if (appTypes.ContainsKey(key.Value))
                    {
                        diags.Add(Diagnostic.Error(key, Codes.TypeNameClash,
                            $"{kind} '{key.Value}' of feature '{q}' has the name of the application type '{key.Value}' in app.yaml, " +
                            $"so '{key.Value}' could mean either; rename the {kind}, or use the application type"));
                        if (section == "types") types[q + "." + key.Value] = null;
                    }

        // A name as seen from a feature: the feature's own type first, then (bare names only) the application type.
        bool TryType(string feature, string name, out YMap? body)
        {
            if (types.TryGetValue(FieldShorthand.Qualify(feature, name), out body)) return true;
            return name.IndexOf('.') < 0 && appTypes.TryGetValue(name, out body);
        }

        foreach (var (q, root) in features)
        {
            foreach (var (_, entity) in Entries(root["entities"]))
                if (entity is YMap e && e["fields"] is YMap fields) ExpandAll(q, fields, part: false);
            foreach (var (_, command) in Entries(root["commands"]))
                if (command is YMap c && c["input"] is YMap input) ExpandAll(q, input, part: false);
            foreach (var (_, valueObject) in Entries(root["valueObjects"]))
                if (valueObject is YMap v && v["fields"] is YMap parts) ExpandAll(q, parts, part: true);
        }

        void ExpandAll(string feature, YMap fields, bool part)
        {
            for (var i = 0; i < fields.Entries.Count; i++)
            {
                var (key, node) = fields.Entries[i];
                var expanded = node switch
                {
                    YScalar s => Short(feature, key, s, part),
                    // A snapshot takes its type from its source; a type beside it is reported by the snapshot rules.
                    YMap m when m["type"] is YScalar t && FieldShorthand.IsTypeName(t.Value) && !SnapshotRules.IsSnapshot(m) => Typed(feature, key, m, t, part),
                    _ => null,
                };
                if (expanded != null) fields.Entries[i] = new(key, expanded);
            }
        }

        // Name / Name? (design D3). A name that does not resolve becomes { type: Name }, which the field rules skip.
        YMap? Short(string feature, YScalar key, YScalar s, bool part)
        {
            // Anything else is not a short field; the schema check has reported it.
            if (!FieldShorthand.TryParse(s.Value, out var name, out var optional)) return null;
            var map = Map(s);
            var qualified = FieldShorthand.Qualify(feature, name);
            if (FieldShorthand.IsBuiltIn(name)) Add(map, Key(s, "type"), Scalar(s, name));
            else if (TryType(feature, name, out var body))
            {
                if (body == null) Add(map, Key(s, "type"), Scalar(s, name));
                else foreach (var facet in Facets)
                    if (body.KeyOf(facet) is { } facetKey) Add(map, facetKey, body[facet]!);
            }
            else if (!part && entities.Contains(qualified)) Add(map, Key(s, "ref"), Scalar(s, name));
            else if (!part && valueObjects.Contains(qualified)) Add(map, Key(s, "value"), Scalar(s, name));
            else
            {
                Unresolved(feature, key, s, name, part);
                Add(map, Key(s, "type"), Scalar(s, name));
            }
            Add(map, Key(s, "required"), Scalar(s, optional ? "false" : "true"));
            return map;
        }

        // { type: Name, ...per-field keys } (design D2). Unresolved or broken types leave the field as written.
        YMap? Typed(string feature, YScalar key, YMap field, YScalar typeName, bool part)
        {
            if (!TryType(feature, typeName.Value, out var body))
            {
                Unresolved(feature, key, typeName, typeName.Value, part, longForm: true);
                return null;
            }
            if (body == null) return null;
            var map = Map(field);
            foreach (var facet in Facets)
            {
                if (body.KeyOf(facet) is not { } typeKey) continue;
                var typeValue = body[facet]!;
                if (facet == "type") { Add(map, field.KeyOf("type")!, typeValue); continue; }
                if (field.KeyOf(facet) is not { } fieldKey || Fixed.Contains(facet)) { Add(map, typeKey, typeValue); continue; }
                var fieldValue = field[facet]!;
                if (facet is "min" or "max" && Number(typeValue) is { } bound && Number(fieldValue) is { } own
                    && (facet == "min" ? own < bound : own > bound))
                    diags.Add(Diagnostic.Error(fieldKey, Codes.TypeFieldOverride,
                        $"field '{key.Value}' may only narrow the {(facet == "min" ? "minimum" : "maximum")} {Show(typeValue)} of type " +
                        $"'{typeName.Value}', but {facet}: {Show(fieldValue)} widens it"));
                Add(map, fieldKey, fieldValue);
            }
            foreach (var (fieldKey, fieldValue) in field.Entries)
            {
                if (fieldKey.Value == "type") continue;
                if (Fixed.Contains(fieldKey.Value))
                {
                    diags.Add(Diagnostic.Error(fieldKey, Codes.TypeFieldOverride,
                        $"'{fieldKey.Value}' is fixed by type '{typeName.Value}' for every field that uses it; remove it from '{key.Value}', or declare another type"));
                    continue;
                }
                // min, max and default the type also declares were merged above.
                if (body.KeyOf(fieldKey.Value) != null) continue;
                Add(map, fieldKey, fieldValue);
            }
            return map;
        }

        void Unresolved(string feature, YScalar key, YScalar at, string name, bool part, bool longForm = false)
        {
            var qualified = FieldShorthand.Qualify(feature, name);
            var target = qualified[..qualified.IndexOf('.')];
            var bare = qualified[(qualified.IndexOf('.') + 1)..];
            if (part && (entities.Contains(qualified) || valueObjects.Contains(qualified)))
            {
                diags.Add(Diagnostic.Error(at, Codes.TypeUnresolved,
                    $"part '{key.Value}' names {(entities.Contains(qualified) ? "the entity" : "the value object")} '{name}', " +
                    "but a value-object part must be a built-in type or a named type"));
                return;
            }
            if (longForm && (entities.Contains(qualified) || valueObjects.Contains(qualified)))
            {
                var keyword = entities.Contains(qualified) ? "ref" : "value";
                diags.Add(Diagnostic.Error(at, Codes.TypeUnresolved,
                    $"field '{key.Value}' has type '{name}', but '{name}' is {(keyword == "ref" ? "an entity" : "a value object")}, not a type; write {keyword}: {name}, or the short form {key.Value}: {name}"));
                return;
            }
            if (features.All(f => f.Qualifier != target))
            {
                var feat = ReferenceRules.Suggest(target, features.Select(f => f.Qualifier));
                diags.Add(Diagnostic.Error(at, Codes.TypeUnresolved,
                    $"field '{key.Value}' names '{name}', but there is no feature '{target}'" +
                    (feat != null ? $"; did you mean '{feat}.{bare}'?" : "")));
                return;
            }
            var candidates = types.Keys.Concat(longForm || part ? [] : entities.Concat(valueObjects))
                .Where(n => n.StartsWith(target + ".", StringComparison.Ordinal)).Select(n => n[(target.Length + 1)..]);
            if (!name.Contains('.')) candidates = candidates.Concat(appTypes.Keys);
            if (!name.Contains('.') && !longForm) candidates = candidates.Concat(FieldShorthand.BuiltIns);
            var suggestion = ReferenceRules.Suggest(bare, candidates);
            var kinds = longForm ? "a built-in type or a named type" : part ? "a built-in type or a named type"
                : "a built-in type, a named type, an entity or a value object";
            diags.Add(Diagnostic.Error(at, Codes.TypeUnresolved,
                $"field '{key.Value}' names '{name}', but that is not {kinds} of feature '{target}'" +
                (suggestion != null ? $"; did you mean '{(name.Contains('.') ? target + "." : "")}{suggestion}'?" : "")));
        }
    }

    static List<KeyValuePair<YScalar, YNode>> Entries(YNode? node) => node is YMap m ? m.Entries : [];

    static YMap Map(YNode at) => new() { File = at.File, Line = at.Line, Col = at.Col };

    static YScalar Key(YNode at, string name) => Scalar(at, name);

    static YScalar Scalar(YNode at, string value) =>
        new() { File = at.File, Line = at.Line, Col = at.Col, Value = value, Style = ScalarStyle.Plain };

    static void Add(YMap map, YScalar key, YNode value) => map.Entries.Add(new(key, value));

    static decimal? Number(YNode node) =>
        node is YScalar s && decimal.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    static string Show(YNode node) => node is YScalar s ? s.Value : "?";
}
