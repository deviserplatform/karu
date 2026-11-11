using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Field conditions (add-conditions-audit-row-filter design D4): <c>requiredWhen</c> and a field's
/// <c>readonlyWhen</c>. Where they are allowed (KARU319: not on a command input, a field of a child entity, a computed
/// field, beside <c>required: true</c>; <c>readonlyWhen</c> not on a state field), the own-fields-only rule of
/// <c>requiredWhen</c> (KARU324, checked first so its errors do not cascade) and then the paths, types and values through
/// <see cref="CommandRules.CheckCondition"/> (KARU320-323, KARU907). A feature whose application file has YAML or schema
/// errors is skipped. The metamodel builder leaves an invalid condition null.</summary>
static class FieldConditionRules
{
    const string RequiredWhen = "requiredWhen";
    const string ReadonlyWhen = "readonlyWhen";

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            CheckCommandInputs(f, diags);
            var stateFields = StateFields(f);
            foreach (var entity in f.Entities.Values)
                if ((f.App!["entities"] as YMap)?[entity.Name] is YMap)
                    CheckEntity(table, f, entity, stateFields, diags);
        }
    }

    /// <summary>The <c>Entity.field</c> keys of the feature's state machines.</summary>
    static HashSet<string> StateFields(FeatureSymbols f) =>
        ((f.App!["stateMachines"] as YMap)?.Entries.Select(e => e.Key.Value) ?? []).ToHashSet();

    /// <summary>Command inputs read no field conditions: the keyword is KARU319 wherever it is written.</summary>
    static void CheckCommandInputs(FeatureSymbols f, List<Diagnostic> diags)
    {
        foreach (var (commandKey, node) in (f.App!["commands"] as YMap)?.Entries ?? [])
            foreach (var (inputKey, inputNode) in ((node as YMap)?["input"] as YMap)?.Entries ?? [])
                if (inputNode is YMap input)
                    foreach (var keyword in new[] { RequiredWhen, ReadonlyWhen })
                        if (input.KeyOf(keyword) is { } at)
                            diags.Add(Diagnostic.Error(at, Codes.FieldConditionMisuse,
                                $"{keyword} applies to entity fields only; '{inputKey.Value}' is an input of command {commandKey.Value}."));
    }

    static void CheckEntity(SymbolTable table, FeatureSymbols f, EntitySymbol entity, HashSet<string> stateFields, List<Diagnostic> diags)
    {
        var isChild = f.Children.ContainsKey(entity.Name);
        foreach (var (fieldKey, fieldNode) in entity.Fields?.Entries ?? [])
        {
            if (fieldNode is not YMap field) continue;
            var name = fieldKey.Value;
            foreach (var keyword in new[] { RequiredWhen, ReadonlyWhen })
            {
                if (field.KeyOf(keyword) is not { } at || field[keyword] is not { } condition) continue;
                string? misuse = null;
                if (isChild)
                    misuse = $"{entity.Name} is a child entity; its fields cannot declare {keyword} yet.";
                else if (field.KeyOf("computed") != null)
                    misuse = $"'{name}' is computed and cannot declare {keyword}.";
                else if (keyword == RequiredWhen && IsTrue(field["required"]))
                    misuse = $"'{name}' is already required; remove required or requiredWhen.";
                else if (keyword == ReadonlyWhen && stateFields.Contains($"{entity.Name}.{name}"))
                    misuse = $"'{name}' is a state field and changes only through commands; it cannot declare readonlyWhen.";
                if (misuse != null)
                {
                    diags.Add(Diagnostic.Error(at, Codes.FieldConditionMisuse, misuse));
                    continue;
                }
                if (keyword == RequiredWhen && OwnFieldsOnly(table, entity, condition, diags)) continue;
                CommandRules.CheckCondition(table, entity, condition, $"field '{name}' of entity '{entity.Name}' {keyword}", diags);
            }
        }
    }

    /// <summary>KARU324 at every path of <paramref name="condition"/> that goes through a reference of
    /// <paramref name="entity"/>; true when any was reported. Value parts (<c>billing.city</c>) are the entity's own.</summary>
    static bool OwnFieldsOnly(SymbolTable table, EntitySymbol entity, YNode condition, List<Diagnostic> diags)
    {
        var reported = false;
        foreach (var path in Paths(condition))
        {
            var dot = path.Value.IndexOf('.');
            if (dot < 0 || entity.Fields?[path.Value[..dot]] is not YMap first || first["ref"] == null) continue;
            diags.Add(Diagnostic.Error(path, Codes.RequiredWhenPath,
                $"requiredWhen may use only {entity.Name}'s own fields; '{path.Value}' goes through the reference '{path.Value[..dot]}'."));
            reported = true;
        }
        return reported;
    }

    /// <summary>The path nodes of an ADR-0002 condition: <c>field</c> of an explicit comparison, the keys of a shorthand.</summary>
    static IEnumerable<YScalar> Paths(YNode node)
    {
        if (node is not YMap m) yield break;
        if (m["all"] is YSeq all)
            foreach (var p in all.Items.SelectMany(Paths)) yield return p;
        else if (m["any"] is YSeq any)
            foreach (var p in any.Items.SelectMany(Paths)) yield return p;
        else if (m.KeyOf("not") != null)
        {
            if (m["not"] is { } inner)
                foreach (var p in Paths(inner)) yield return p;
        }
        else if (m.KeyOf("field") != null)
        {
            if (m["field"] is YScalar path) yield return path;
        }
        else
            foreach (var (key, _) in m.Entries) yield return key;
    }

    static bool IsTrue(YNode? n) =>
        n is YScalar s && YamlTreeLoader.ScalarToJson(s) is { Type: Newtonsoft.Json.Linq.JTokenType.Boolean } j && (bool)j;
}
