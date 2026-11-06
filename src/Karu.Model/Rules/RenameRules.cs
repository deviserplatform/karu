using System.Text.RegularExpressions;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Rules for the <c>renamedFrom</c> field hint (KARU313): it names a previous field name that no longer
/// exists in the entity, is used once per entity, and applies to entity fields only.</summary>
static partial class RenameRules
{
    [GeneratedRegex("^[a-z][A-Za-z0-9]*$")]
    private static partial Regex CamelCase();

    /// <summary>Registry hints are qualified names, separate for entity types and approval definitions. They never
    /// participate in field renames or change business storage-name derivation/snapshots (design D4).</summary>
    public static void CheckRegistries(LoadedModel model, List<Diagnostic> diags)
    {
        foreach (var kind in new[] { "entities", "approvals" })
        {
            var current = new HashSet<string>(StringComparer.Ordinal);
            var hints = new Dictionary<string, (string Old, YScalar At)>(StringComparer.Ordinal);
            foreach (var feature in model.Features)
            {
                if (feature.App?.Root is not YMap app || CommandRules.HasStructuralErrors(feature.App.Path, diags)) continue;
                var qualifier = Naming.PascalCase(feature.Folder);
                foreach (var (key, node) in (app[kind] as YMap)?.Entries ?? [])
                {
                    var name = qualifier + "." + key.Value;
                    current.Add(name);
                    if ((node as YMap)?["renamedFrom"] is YScalar hint)
                        hints.TryAdd(name, (hint.Value.Contains('.') ? hint.Value : qualifier + "." + hint.Value, hint));
                }
            }
            var claims = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, hint) in hints)
            {
                if (hint.Old == name)
                    diags.Add(Diagnostic.Error(hint.At, Codes.RegistryRenameHint,
                        $"registry '{name}' cannot be renamed from itself; remove renamedFrom"));
                else if (current.Contains(hint.Old))
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal) { name };
                    var next = hint.Old;
                    while (seen.Add(next) && hints.TryGetValue(next, out var edge)) next = edge.Old;
                    var cycle = next == name;
                    diags.Add(Diagnostic.Error(hint.At, Codes.RegistryRenameHint,
                        $"registry '{hint.Old}' is still declared in {kind}; '{name}' cannot claim it" +
                        (cycle ? "; the renamedFrom hints form a rename cycle" : "")));
                }
                if (!claims.TryAdd(hint.Old, name))
                    diags.Add(Diagnostic.Error(hint.At, Codes.RegistryRenameHint,
                        $"registry old name '{hint.Old}' is already claimed by '{claims[hint.Old]}' in {kind}; each old name may be claimed once per registry kind"));
            }
        }
    }

    /// <summary>Checks the hints of one entity's fields. Runs after the per-field loop, so it sees every declared field.
    /// A value that is not a camelCase name has already been reported by the schema check and is skipped.</summary>
    public static void Check(YScalar entityKey, YMap fields, List<Diagnostic> diags)
    {
        var declared = fields.Entries.Select(e => e.Key.Value).ToHashSet();
        var used = new Dictionary<string, string>();
        foreach (var (fieldKey, fieldNode) in fields.Entries)
        {
            if (fieldNode is not YMap field || field["renamedFrom"] is not YScalar hint || !CamelCase().IsMatch(hint.Value))
                continue;
            var name = fieldKey.Value;
            var old = hint.Value;
            if (old == name)
                diags.Add(Diagnostic.Error(hint, Codes.RenameHint,
                    $"a field cannot be renamed from itself; remove 'renamedFrom' from '{name}'"));
            else if (old == FieldDef.PlatformId.Name || old == FieldDef.PlatformDeletedAt.Name)
                diags.Add(Diagnostic.Error(hint, Codes.RenameHint,
                    $"'{old}' is a platform field and cannot be renamed; remove 'renamedFrom' from '{name}'"));
            else if (declared.Contains(old))
                diags.Add(Diagnostic.Error(hint, Codes.RenameHint,
                    $"'{old}' is still declared in {entityKey.Value}; 'renamedFrom' names the field's previous name, which no longer exists"));
            else if (!used.TryAdd(old, name))
                diags.Add(Diagnostic.Error(hint, Codes.RenameHint,
                    $"field '{used[old]}' is already renamed from '{old}'; each previous name can be used once"));
        }
    }

    /// <summary>A command input is not stored, so it has nothing to rename; the error sits on the renamedFrom key.</summary>
    public static void CheckInput(YScalar inputKey, YMap input, List<Diagnostic> diags)
    {
        if (input.KeyOf("renamedFrom") is { } key)
            diags.Add(Diagnostic.Error(key, Codes.RenameHint,
                $"'renamedFrom' applies to entity fields only; remove it from the input '{inputKey.Value}'"));
    }
}
