using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Quartz;

namespace Karu.Model.Rules;

/// <summary>Rules for <c>infra/jobs.yaml</c> (add-jobs-and-escalation design D1.7, D1.17, D4): job and contract names
/// (KARU305), the contract a job names and the queries and commands a contract lists (KARU710, with an unused contract
/// as a warning) and the cron expression (KARU711, parsed by Quartz's own CronExpression constructor, as the scheduler does, so <c>karu validate</c> and the
/// scheduler cannot disagree). This is the only file of the model project that uses Quartz. The file is skipped when it
/// has YAML or schema errors; a name into a feature whose application file has such errors is not reported.</summary>
static class JobRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        if (model.Jobs?.Root is not YMap root || CommandRules.HasStructuralErrors(model.Jobs.Path, diags)) return;
        var table = CommandRules.Symbols(model);
        var jobs = root["jobs"] as YMap;
        var contracts = root["contracts"] as YMap;
        var misnamed = new HashSet<YScalar>();
        foreach (var (key, _) in jobs?.Entries ?? [])
            NameRules.CheckJobFileName(key, "job", diags);
        foreach (var (key, _) in contracts?.Entries ?? [])
            if (!NameRules.CheckJobFileName(key, "job contract", diags)) misnamed.Add(key);

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, body) in jobs?.Entries ?? [])
        {
            if (body is not YMap job) continue;
            if (job["contract"] is YScalar contract)
            {
                used.Add(contract.Value);
                if (contracts?.KeyOf(contract.Value) == null)
                {
                    var names = (contracts?.Entries ?? []).Select(e => e.Key.Value);
                    diags.Add(Diagnostic.Error(contract, Codes.JobReference,
                        $"No job contract '{contract.Value}' is declared in infra/jobs.yaml{Suggestion(ReferenceRules.Suggest(contract.Value, names))}."));
                }
            }
            if ((job["schedule"] as YMap)?["cron"] is YScalar cron) CheckCron(cron, diags);
        }

        var completions = Completions(table);
        foreach (var (key, body) in contracts?.Entries ?? [])
        {
            if (body is not YMap contract) continue;
            CheckList(model, table, completions, contract["queries"] as YSeq, command: false, diags);
            CheckList(model, table, completions, contract["commands"] as YSeq, command: true, diags);
            if (!used.Contains(key.Value) && !misnamed.Contains(key))
                diags.Add(Diagnostic.Warning(key, Codes.JobReference, $"Job contract '{key.Value}' is not used by any job."));
        }
    }

    static string Suggestion(string? name) => name == null ? "" : $" (did you mean '{name}'?)";

    // ---- cron (KARU711) ----

    static void CheckCron(YScalar at, List<Diagnostic> diags)
    {
        var text = at.Value;
        if (Valid(text, out var reason)) return;
        var fields = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 5)
        {
            var guess = FiveFieldSuggestion(fields);
            diags.Add(Diagnostic.Error(at, Codes.JobSchedule,
                $"'{text}' is not a Quartz cron expression: Quartz cron starts with a seconds field (seconds minutes hours day-of-month month day-of-week [year])"
                + (guess != null && Valid(guess, out _) ? $"; did you mean '{guess}'?" : ".")));
            return;
        }
        diags.Add(Diagnostic.Error(at, Codes.JobSchedule,
            $"'{text}' is not a Quartz cron expression: {reason.TrimEnd().TrimEnd('.')}."));
    }

    /// <summary>Prefix <c>0 </c>; then day-of-week <c>*</c> becomes <c>?</c>, else day-of-month <c>*</c> becomes <c>?</c> (Quartz
    /// needs one of the two to be <c>?</c>). The caller offers it only when Quartz accepts it.</summary>
    static string? FiveFieldSuggestion(string[] f)
    {
        var parts = f.ToArray();   // minutes hours day-of-month month day-of-week
        if (parts[4] == "*") parts[4] = "?";
        else if (parts[2] == "*") parts[2] = "?";
        return "0 " + string.Join(' ', parts);
    }

    static bool Valid(string cron, out string reason)
    {
        try
        {
            _ = new CronExpression(cron);   // what the scheduler builds; throws FormatException with the reason
            reason = "";
            return true;
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            reason = e.Message;
            return false;
        }
    }

    // ---- contract lists (KARU710) ----

    /// <summary>Qualified command name → qualified name of the first approval it completes (onApproved or onRejected).</summary>
    static Dictionary<string, string> Completions(SymbolTable table)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in table.Features)
            foreach (var (key, node) in (f.App?["approvals"] as YMap)?.Entries ?? [])
                foreach (var completion in new[] { "onApproved", "onRejected" })
                {
                    var value = (node as YMap)?[completion];
                    var text = (value as YScalar ?? (value as YMap)?["command"] as YScalar)?.Value;
                    if (text == null) continue;
                    result.TryAdd(text.Contains('.') ? text : $"{f.Qualifier}.{text}", $"{f.Qualifier}.{key.Value}");
                }
        return result;
    }

    static void CheckList(LoadedModel model, SymbolTable table, Dictionary<string, string> completions, YSeq? list, bool command, List<Diagnostic> diags)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var what = command ? "command" : "query";
        foreach (var item in list?.Items.OfType<YScalar>() ?? [])
        {
            var text = item.Value;
            if (!seen.Add(text))
            {
                diags.Add(Diagnostic.Error(item, Codes.JobReference, $"{text} is listed twice."));
                continue;
            }
            var dot = text.IndexOf('.');
            if (dot < 0)
            {
                var matches = table.Features.Where(f => Names(f, command).Contains(text)).Select(f => $"{f.Qualifier}.{text}").ToList();
                diags.Add(Diagnostic.Error(item, Codes.JobReference,
                    $"Names in infra/jobs.yaml are written Feature.Name{Suggestion(matches.Count == 1 ? matches[0] : null)}."));
                continue;
            }
            var feature = table.Find(text[..dot]);
            var name = text[(dot + 1)..];
            if (feature != null && !Checkable(model, table, feature)) continue;
            if (feature == null || !Names(feature, command).Contains(name))
            {
                var candidates = (feature == null ? table.Features.Where(f => Checkable(model, table, f)) : [feature])
                    .SelectMany(f => Names(f, command).Select(n => $"{f.Qualifier}.{n}"));
                diags.Add(Diagnostic.Error(item, Codes.JobReference,
                    $"No {what} '{text}' exists{Suggestion(ReferenceRules.Suggest(text, candidates))}."));
                continue;
            }
            if (command) CheckCommand(feature, name, text, item, completions, diags);
            else CheckQuery(feature, name, text, item, diags);
        }
    }

    /// <summary>A job runs a YAML query without parameters (design D1.11): a sql query, or a query with a required
    /// parameter, is refused; an optional parameter is simply left out.</summary>
    static void CheckQuery(FeatureSymbols feature, string name, string text, YScalar item, List<Diagnostic> diags)
    {
        if ((feature.App?["queries"] as YMap)?[name] is not YMap body) return;
        if (body.KeyOf("sql") != null)
        {
            diags.Add(Diagnostic.Error(item, Codes.JobReference, $"{text} is a sql query; a job cannot run sql queries yet."));
            return;
        }
        var required = (body["params"] as YMap)?.Entries.FirstOrDefault(e => e.Value is YMap p && QueryRules.IsTrue(p["required"])).Key;
        if (required != null)
            diags.Add(Diagnostic.Error(item, Codes.JobReference,
                $"A job passes no parameters, so it cannot run {text}, a query with the required parameter '{required.Value}'; an optional parameter is left out."));
    }

    static void CheckCommand(FeatureSymbols feature, string name, string text, YScalar item, Dictionary<string, string> completions, List<Diagnostic> diags)
    {
        var body = (feature.App!["commands"] as YMap)?[name] as YMap;
        if (body?["kind"] is YScalar kind)
        {
            diags.Add(Diagnostic.Error(item, Codes.JobReference,
                $"{text} is a kind: {kind.Value} command; a job runs custom commands only."));
            return;
        }
        var permission = (feature.App["permissions"] as YMap)?[name];
        if (!AccessRules.IsSystemOnly(permission))
        {
            var roles = permission is YSeq seq ? string.Join(", ", seq.Items.OfType<YScalar>().Select(s => s.Value)) : "";
            diags.Add(Diagnostic.Error(item, Codes.JobReference,
                $"A job runs commands as System, so {text} needs exactly [System] permission; it has [{roles}]."));
            return;
        }
        if (completions.TryGetValue(text, out var approval))
            diags.Add(Diagnostic.Error(item, Codes.JobReference, $"{text} completes {approval}; only the approval may run it."));
    }

    static IEnumerable<string> Names(FeatureSymbols f, bool command) =>
        command ? (f.App?["commands"] as YMap)?.Entries.Select(e => e.Key.Value) ?? [] : f.Queries.Keys;

    /// <summary>The feature's application file is readable and free of YAML and schema errors.</summary>
    static bool Checkable(LoadedModel model, SymbolTable table, FeatureSymbols f) =>
        !f.Incomplete && !CommandRules.HasStructuralErrors(model.Features[table.Features.IndexOf(f)].App!.Path, model.Diagnostics);
}
