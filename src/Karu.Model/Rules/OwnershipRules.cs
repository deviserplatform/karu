using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>An entity's <c>ownership</c> (add-record-ownership design D1): <c>field</c> names a declared, writable string
/// field (KARU332); <c>via</c> names a reference to an entity owned by <c>field</c> (KARU333); exactly one of them, no
/// <c>staff</c> with <c>via</c>, and none on a child entity (KARU334). Staff roles are checked by <see cref="AccessRules"/>
/// (KARU811, KARU813) and <c>sets</c> on the owner field by <see cref="CommandRules"/> (KARU335). A feature whose
/// application file has YAML or schema errors is skipped.</summary>
static class OwnershipRules
{
    /// <summary>Keys that make a field unfit to hold the owner: the platform writes it once, at create.</summary>
    static readonly string[] Unfit = ["default", "readonlyWhen", "requiredWhen"];

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var entity in f.Entities.Values)
            {
                if (entity.Body?["ownership"] is not YMap ownership) continue;
                var at = entity.Body.KeyOf("ownership")!;
                if (f.Children.TryGetValue(entity.Name, out var child))
                {
                    diags.Add(Diagnostic.Error(at, Codes.OwnershipShape,
                        $"{entity.Name} is a child entity; its rows belong to the owner of its {child.Root} and cannot have an ownership"));
                    continue;
                }
                var field = ownership["field"] as YScalar;
                var via = ownership["via"] as YScalar;
                if ((field == null) == (via == null))
                {
                    diags.Add(Diagnostic.Error(at, Codes.OwnershipShape,
                        $"the ownership of {entity.Name} declares exactly one of field (the string field that holds the owner) and via (a reference to an owned entity)"));
                    continue;
                }
                if (via != null && ownership.KeyOf("staff") is { } staff)
                    diags.Add(Diagnostic.Error(staff, Codes.OwnershipShape,
                        $"staff belongs to an ownership with field; an ownership via '{via.Value}' uses the staff roles of the entity that '{via.Value}' references"));
                if (field != null) CheckField(entity, field, diags);
                else CheckVia(table, f, entity, via!, diags);
            }
        }
    }

    static void CheckField(EntitySymbol entity, YScalar field, List<Diagnostic> diags)
    {
        var prefix = $"the owner field of {entity.Name} must be a declared string field";
        if (entity.Fields?[field.Value] is not { } node)
        {
            var strings = (entity.Fields?.Entries ?? []).Where(e => e.Value is YMap m && m["type"] is YScalar { Value: "string" }).Select(e => e.Key.Value);
            var s = ReferenceRules.Suggest(field.Value, strings);
            diags.Add(Diagnostic.Error(field, Codes.OwnershipField,
                $"{prefix}, but {entity.Name} has no field '{field.Value}'" + (s != null ? $"; did you mean '{s}'?" : $"; add e.g. {field.Value}: {{ type: string, max: 300 }}")));
            return;
        }
        if (node is not YMap body) return;   // reported by the schema check
        if (body["snapshot"] is YScalar copied)
        {
            diags.Add(Diagnostic.Error(field, Codes.SnapshotField,
                $"{prefix}, but '{field.Value}' is a snapshot of {copied.Value}, which the platform copies from the reference"));
            return;
        }
        var kind = body["ref"] != null ? "a reference" : body["value"] != null ? "a value field" : body["computed"] != null ? "computed"
            : body["type"] is YScalar { Value: not "string" } t ? $"of type {t.Value}" : null;
        if (kind != null)
        {
            diags.Add(Diagnostic.Error(field, Codes.OwnershipField, $"{prefix}, but '{field.Value}' is {kind}"));
            return;
        }
        if (Unfit.FirstOrDefault(k => body.KeyOf(k) != null) is { } key)
            diags.Add(Diagnostic.Error(field, Codes.OwnershipField,
                $"{prefix} without {key}; the platform sets '{field.Value}' from the signed-in user when a record is created, and it never changes"));
    }

    static void CheckVia(SymbolTable table, FeatureSymbols f, EntitySymbol entity, YScalar via, List<Diagnostic> diags)
    {
        var prefix = $"the ownership of {entity.Name} is via '{via.Value}', which must be a reference to an entity with an ownership by field";
        if (entity.Fields?[via.Value] is not YMap body || body["ref"] is not YScalar reference)
        {
            var refs = (entity.Fields?.Entries ?? []).Where(e => e.Value is YMap m && m["ref"] != null).Select(e => e.Key.Value);
            var s = ReferenceRules.Suggest(via.Value, refs);
            diags.Add(Diagnostic.Error(via, Codes.OwnershipVia,
                $"{prefix}, but {entity.Name} has no reference field '{via.Value}'" + (s != null ? $"; did you mean '{s}'?" : "")));
            return;
        }
        if (ReferenceRules.Resolve(table, f, reference, "", null) is not { } target) return;   // reported by ReferenceRules
        var owned = target.Body?["ownership"] as YMap;
        if (owned?["field"] is YScalar || (owned != null && owned["via"] is not YScalar)) return;   // owned, or reported at the target
        diags.Add(Diagnostic.Error(via, Codes.OwnershipVia, owned == null
            ? $"{prefix}, but {target.QualifiedName} declares no ownership; add ownership: {{ field: owner }} to {target.Name}"
            : $"{prefix}, but {target.QualifiedName} is itself owned via a reference; reference the entity that holds the owner field instead"));
    }
}
