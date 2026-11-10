using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Value-object rules (add-children-and-value-objects design D4): names (KARU305, KARU505) and parts of the
/// declared value objects, and the resolution of a field's <c>value:</c> (KARU315, with did-you-mean). The scalar-only
/// rules for command inputs, <c>sets</c>, event payloads and <c>unique</c> (KARU316) sit with the places that read
/// those keys (<see cref="CommandRules"/>, <see cref="EventRules"/>, <see cref="FieldRules"/>); flattened column
/// clashes (KARU504) are found by <see cref="NameRules"/>. The metamodel builder relies on these rules.</summary>
static class ValueObjectRules
{
    /// <summary>Checks the value objects of one feature: the name, then the parts like entity fields (casing, column
    /// clashes between parts, enum values, defaults, decimal limits, rename hints).</summary>
    public static void Check(FeatureSymbols feature, YMap valueObjects, IReadOnlyList<DialectLimits> limits, List<Diagnostic> diags)
    {
        foreach (var (key, node) in valueObjects.Entries)
        {
            NameRules.CheckValueObject(key, feature, diags);
            if (node is not YMap body || body["fields"] is not YMap fields) continue;
            var columns = new Dictionary<string, string>();
            foreach (var (partKey, partNode) in fields.Entries)
            {
                NameRules.CheckField(partKey, columns, diags);
                // A part without 'type' (a ref-only or value-only part) has been reported by the schema check.
                if (partNode is YMap part && part.KeyOf("type") != null) FieldRules.Check(partKey, part, limits, diags);
            }
            RenameRules.Check(key, fields, diags);
        }
    }

    /// <summary>KARU315: resolves <c>Name</c> (this feature) or <c>Feature.Name</c> to its value object. Reports at
    /// <paramref name="node"/>; returns null when it does not resolve.</summary>
    public static ValueObjectSymbol? Resolve(SymbolTable table, FeatureSymbols from, YScalar node, List<Diagnostic>? diags)
    {
        var text = node.Value;
        var dot = text.IndexOf('.');
        var target = from;
        var name = text;
        if (dot >= 0)
        {
            var qualifier = text[..dot];
            name = text[(dot + 1)..];
            target = table.Find(qualifier);
            if (target == null)
            {
                var s = ReferenceRules.Suggest(qualifier, table.Features.Select(x => x.Qualifier));
                diags?.Add(Diagnostic.Error(node, Codes.ValueObjectUnresolved,
                    $"value object '{text}' is not declared in {qualifier}; there is no feature '{qualifier}'" +
                    (s != null ? $", did you mean '{s}.{name}'?" : $". Features: {string.Join(", ", table.Features.Select(x => x.Qualifier))}")));
                return null;
            }
        }
        if (target.ValueObjects.TryGetValue(name, out var found)) return found;
        if (target.Incomplete) return null;
        string hint;
        var elsewhere = dot < 0
            ? table.Features.Where(x => x != target).Select(x => x.ValueObjects.GetValueOrDefault(name)).FirstOrDefault(x => x != null)
            : null;
        var names = target.ValueObjects.Keys.ToList();
        if (elsewhere != null)
            hint = $"; '{name}' is a value object of feature '{elsewhere.Feature.Qualifier}', so write '{elsewhere.QualifiedName}'";
        else if (ReferenceRules.Suggest(name, names) is { } suggestion)
            hint = $"; did you mean '{(dot >= 0 ? target.Qualifier + "." : "")}{suggestion}'?";
        else
            hint = names.Count > 0 ? $". Value objects: {string.Join(", ", names)}" : "; declare it under valueObjects";
        diags?.Add(Diagnostic.Error(node, Codes.ValueObjectUnresolved,
            $"value object '{text}' is not declared in {target.Qualifier}{hint}"));
        return null;
    }

    /// <summary>The value object of an entity field node that declares <c>value:</c> and nothing else that decides
    /// its kind, or null (not a value field, or the name does not resolve; reported elsewhere).</summary>
    public static ValueObjectSymbol? OfField(SymbolTable table, FeatureSymbols from, YNode? fieldNode) =>
        fieldNode is YMap { } f && f["value"] is YScalar v && f.KeyOf("type") == null && f.KeyOf("ref") == null
            ? Resolve(table, from, v, null) : null;
}
