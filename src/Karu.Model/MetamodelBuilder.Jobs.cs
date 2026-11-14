using System.Text.RegularExpressions;
using System.Xml;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Yaml;

namespace Karu.Model;

public static partial class MetamodelBuilder
{
    // ---- jobs and step escalation (the schemas have checked the shape; the job and escalation rules check the meaning) ----
    // Semantically invalid input never throws and never reaches a constructor that would refuse it:
    //  - a job or contract without its required keys is left out (the schema reports it); a name is kept exactly as written,
    //    qualified or not, declared or not, duplicated or not (KARU710 reports it); a cron is kept as written (KARU711);
    //  - a step `escalate` whose `after` is not P<d>D, PT<h>H, PT<m>M or a combination, is under one minute or overflows, or
    //    whose role is empty or System, builds the step WITHOUT escalation (KARU821 reports it; a model with errors is never
    //    built).

    // Days, hours and minutes only (D1.10): at least one component, a T only with an hour or minute part.
    static readonly Regex EscalationDuration = new(@"^P(?=\d|T\d)(\d+D)?(T(?=\d)(\d+H)?(\d+M)?)?$", RegexOptions.Compiled);

    /// <summary>The jobs of <c>infra/jobs.yaml</c>, or <see cref="JobBindingDef.Empty"/> without the file.</summary>
    static JobBindingDef BuildJobBinding(LoadedModel loaded)
    {
        if (loaded.Jobs?.Root is not YMap root) return JobBindingDef.Empty;
        var jobs = new List<JobDef>();
        foreach (var (key, node) in (root["jobs"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap job || key.Value.Length == 0) continue;
            if (OptionalText((job["schedule"] as YMap)?["cron"]) is not { Length: > 0 } cron || OptionalText(job["contract"]) is not { Length: > 0 } contract) continue;
            jobs.Add(new JobDef(key.Value, cron, contract));
        }
        var contracts = new List<JobContractDef>();
        foreach (var (key, node) in (root["contracts"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap contract || key.Value.Length == 0) continue;
            contracts.Add(new JobContractDef(key.Value, Names(contract["queries"]), Names(contract["commands"])));
        }
        return jobs.Count == 0 && contracts.Count == 0 ? JobBindingDef.Empty : new JobBindingDef(jobs, contracts);

        static List<string> Names(YNode? list) =>
            (list as YSeq)?.Items.Select(OptionalText).OfType<string>().Where(n => n.Length > 0).ToList() ?? [];
    }

    /// <summary>The escalation of a step, or null when absent or not expressible (see above).</summary>
    static ApprovalEscalationDef? Escalation(YNode? node)
    {
        if (node is not YMap escalate) return null;
        if (OptionalText(escalate["after"]) is not { } after || !EscalationDuration.IsMatch(after)) return null;
        if (OptionalText((escalate["to"] as YMap)?["role"]) is not { Length: > 0 } role || role == "System") return null;
        TimeSpan span;
        try { span = XmlConvert.ToTimeSpan(after); }
        catch (Exception e) when (e is FormatException or OverflowException) { return null; }
        if (span < ApprovalEscalationDef.MinAfter) return null;
        return new ApprovalEscalationDef(span, XmlConvert.ToString(span), role);
    }
}
