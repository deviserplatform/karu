using System.Text.RegularExpressions;
using System.Xml;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Step escalation (add-jobs-and-escalation design D1.10, D1.11, D4; KARU821): <c>escalate.after</c> is an ISO 8601
/// duration in days, hours and minutes of at least PT1M; <c>escalate.to.role</c> is a declared application role, not
/// System, not the step's own role, and allowed to read the approval's entity when access checks are on. Every problem
/// is reported at the offending value. A feature whose application file has YAML or schema errors is skipped. The
/// metamodel builder leaves a step without <c>Escalate</c> for whatever is reported here.</summary>
static partial class EscalationRules
{
    /// <summary>The same pattern the builder reads (MetamodelBuilder.Jobs.cs): P&lt;d&gt;D, PT&lt;h&gt;H, PT&lt;m&gt;M and combinations.</summary>
    [GeneratedRegex(@"^P(?=\d|T\d)(\d+D)?(T(?=\d)(\d+H)?(\d+M)?)?$")] private static partial Regex Duration();

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        var declared = (((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items ?? [])
            .OfType<YScalar>().Select(s => s.Value).Where(s => s != "System").Distinct().ToList();
        for (var i = 0; i < table.Features.Count; i++)
        {
            var f = table.Features[i];
            if (f.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var (_, node) in (f.App!["approvals"] as YMap)?.Entries ?? [])
            {
                if (node is not YMap approval) continue;
                var entity = EntityOf(f, approval);
                foreach (var step in (approval["steps"] as YSeq)?.Items.OfType<YMap>() ?? [])
                    if (step["escalate"] is YMap escalate) CheckStep(f, entity, step, escalate, declared, diags);
            }
        }
    }

    static void CheckStep(FeatureSymbols f, EntitySymbol? entity, YMap step, YMap escalate, List<string> declared, List<Diagnostic> diags)
    {
        if (escalate["after"] is YScalar after && !IsDelay(after.Value))
            diags.Add(Diagnostic.Error(after, Codes.ApprovalEscalation,
                $"'{after.Value}' is not an escalation delay: write an ISO 8601 duration in days, hours and minutes of at least PT1M, for example P30D or PT4H."));
        if ((escalate["to"] as YMap)?["role"] is not YScalar role) return;
        if (role.Value == "System")
        {
            diags.Add(Diagnostic.Error(role, Codes.ApprovalEscalation, "System is not a role people hold; name an application role."));
            return;
        }
        if (!declared.Contains(role.Value))
        {
            diags.Add(Diagnostic.Error(role, Codes.ApprovalEscalation,
                $"Role '{role.Value}' is not declared in app.yaml; declared roles: {(declared.Count == 0 ? "none" : string.Join(", ", declared))}."));
            return;
        }
        var own = (step["approvers"] as YMap)?["role"] as YScalar;
        if (own != null && own.Value == role.Value)
        {
            var name = (step["name"] as YScalar)?.Value ?? "The step";
            diags.Add(Diagnostic.Error(role, Codes.ApprovalEscalation,
                $"{name} already asks {role.Value}; escalation must name another role than the step's approvers."));
            return;
        }
        // Access checks are on exactly when roles are declared, and the role is declared here.
        if (entity != null && !MayRead(f, entity, role.Value))
            diags.Add(Diagnostic.Error(role, Codes.ApprovalEscalation,
                $"{role.Value} may not read {entity.QualifiedName}, so its approvers could not decide; add {role.Value} to {entity.Name}'s read permission or escalate to another role."));
    }

    /// <summary>The same test as the builder: the pattern, at least PT1M, and a value <see cref="XmlConvert"/> can read.</summary>
    static bool IsDelay(string text)
    {
        if (!Duration().IsMatch(text)) return false;
        try { return XmlConvert.ToTimeSpan(text) >= ApprovalEscalationDef.MinAfter; }
        catch (Exception e) when (e is FormatException or OverflowException) { return false; }
    }

    /// <summary>The role is in the entity's read list; an entity without a permissions entry or read list has no reader.</summary>
    static bool MayRead(FeatureSymbols f, EntitySymbol entity, string role) =>
        (((f.App!["permissions"] as YMap)?[entity.Name] as YMap)?["read"] as YSeq)?.Items
            .OfType<YScalar>().Any(r => r.Value == role) == true;

    /// <summary>The approval's own-feature entity, or null when <c>on</c> names none (reported by ApprovalRules).</summary>
    static EntitySymbol? EntityOf(FeatureSymbols f, YMap approval)
    {
        if (approval["on"] is not YScalar on) return null;
        var dot = on.Value.IndexOf('.');
        var name = dot < 0 ? on.Value : on.Value[..dot] == f.Qualifier ? on.Value[(dot + 1)..] : null;
        return name != null && f.Entities.TryGetValue(name, out var entity) ? entity : null;
    }
}
