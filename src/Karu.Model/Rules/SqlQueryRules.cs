using System.Text.RegularExpressions;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Rules for sql queries (design D8). This part checks the keyword shape of every query (KARU326): a sql query
/// takes <c>columns</c> and <c>reads</c> instead of <c>from</c> and <c>select</c>, and the sql keys belong to sql queries
/// only. It also checks the result columns (KARU305, KARU304, KARU326 when columns or reads are missing), the entities
/// in <c>reads</c> (KARU905), <c>unfiltered</c> against row filters (KARU822) and the permission entry (KARU823). A file
/// that has YAML or schema errors is skipped, because the shape cannot be read from it.</summary>
static partial class SqlQueryRules
{
    static readonly string[] YamlKeys = ["from", "select", "where", "orderBy"];
    static readonly string[] SqlKeys = ["columns", "reads", "unfiltered", "maxRows"];

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        foreach (var f in model.Features)
        {
            if (f.App is not { Root: YMap root } app || CommandRules.HasStructuralErrors(app.Path, diags)) continue;
            foreach (var (key, node) in (root["queries"] as YMap)?.Entries ?? [])
                if (node is YMap q) CheckShape(key, q, diags);
        }
        CheckSqlQueries(model, diags);
    }

    // ---- columns, reads, unfiltered, permission (design D8) ----

    [GeneratedRegex("^[a-z][A-Za-z0-9]*$")] private static partial Regex CamelRx();

    static void CheckSqlQueries(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        var roles = (((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items ?? []).OfType<YScalar>().Select(r => r.Value).Distinct().ToList();
        for (var i = 0; i < model.Features.Count; i++)
        {
            var feature = table.Features[i];
            if (feature.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var (key, node) in (feature.App!["queries"] as YMap)?.Entries ?? [])
            {
                if (node is not YMap q || q["sql"] == null) continue;
                var name = key.Value;
                CheckColumns(name, key, q, diags);
                CheckReads(model, table, feature, name, key, q, diags);
                CheckPermission(feature, roles, name, key, diags);
            }
        }
    }

    static void CheckColumns(string name, YScalar key, YMap q, List<Diagnostic> diags)
    {
        if (q["columns"] is not YMap columns)
        {
            if (q.KeyOf("columns") == null)
                diags.Add(Diagnostic.Error(key, Codes.SqlQueryShape,
                    $"query '{name}' has sql but no columns; list each result column with its type, e.g. columns: {{ total: decimal }}"));
            return;   // otherwise reported by the schema check
        }
        foreach (var (column, _) in columns.Entries)
        {
            if (column.Value == "id")
                diags.Add(Diagnostic.Error(column, Codes.ReservedFieldId,
                    $"query '{name}' has a column 'id', but rows of a sql query carry no id; name the column after what it holds, e.g. productId"));
            else if (!CamelRx().IsMatch(column.Value))
                diags.Add(Diagnostic.Error(column, Codes.NameCasing,
                    $"column names are camelCase, e.g. {Suggest(column.Value)}; '{column.Value}' is not"));
        }
    }

    /// <summary>A camelCase spelling of <paramref name="name"/> for the hint.</summary>
    static string Suggest(string name)
    {
        var words = Regex.Split(name, "[^A-Za-z0-9]+|(?<=[a-z0-9])(?=[A-Z])").Where(w => w.Length > 0).ToArray();
        if (words.Length == 0) return "name";
        var s = string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + (w.All(char.IsUpper) ? w[1..].ToLowerInvariant() : w[1..])));
        return char.IsLetter(s[0]) ? char.ToLowerInvariant(s[0]) + s[1..] : "name";
    }

    static void CheckReads(LoadedModel model, SymbolTable table, FeatureSymbols feature, string name, YScalar key, YMap q, List<Diagnostic> diags)
    {
        if (q["reads"] is not YSeq reads)
        {
            if (q.KeyOf("reads") == null)
                diags.Add(Diagnostic.Error(key, Codes.SqlQueryShape,
                    $"query '{name}' has sql but no reads; list the entities the SQL reads, e.g. reads: [Product]"));
            return;
        }
        var entities = new List<(YScalar Item, EntitySymbol Entity)>();
        var complete = true;
        foreach (var item in reads.Items.OfType<YScalar>())
        {
            if (ResolveRead(model, table, feature, item, diags) is { } entity) entities.Add((item, entity));
            else complete = false;
        }
        var unfiltered = q["unfiltered"] is YScalar { Value: "true" };
        var anyFilter = false;
        foreach (var (item, entity) in entities)
        {
            if (entity.Body is not { } body) continue;
            var by = body["rowFilter"] is YScalar filter ? $"{filter.Value}, the row filter of {entity.QualifiedName}"
                : body["rowFilter"] is YMap ? $"the row filter of {entity.QualifiedName}"
                : body["ownership"] is YMap ? $"the ownership of {entity.QualifiedName}"
                : null;
            if (by == null) continue;
            anyFilter = true;
            if (!unfiltered)
                diags.Add(Diagnostic.Error(item, Codes.SqlUnfiltered,
                    $"the SQL is not filtered by {by}; sql query '{name}' must say unfiltered: true to read it"));
        }
        if (unfiltered && complete && !anyFilter && q.KeyOf("unfiltered") is { } at)
            diags.Add(Diagnostic.Error(at, Codes.SqlUnfiltered,
                $"sql query '{name}' says unfiltered: true, but no entity in reads has a row filter or an ownership; remove unfiltered"));
    }

    /// <summary>A reads item resolves like a contract's reads item (KARU905, wording of <c>ContractRules</c>): an entity of
    /// the feature, or <c>Feature.Entity</c>. Reports and returns null when it does not.</summary>
    static EntitySymbol? ResolveRead(LoadedModel model, SymbolTable table, FeatureSymbols feature, YScalar item, List<Diagnostic> diags)
    {
        var text = item.Value;
        var dot = text.IndexOf('.');
        var target = feature;
        var name = text;
        if (dot >= 0)
        {
            var qualifier = text[..dot];
            name = text[(dot + 1)..];
            if (table.Find(qualifier) is not { } found)
            {
                diags.Add(Diagnostic.Error(item, Codes.ReadsTarget, $"feature '{qualifier}' is not listed in app.yaml"));
                return null;
            }
            target = found;
        }
        if (target.Entities.TryGetValue(name, out var entity)) return entity;
        if (target.Incomplete) return null;
        if (KindOf(model, table, target, name) is { } kind)
        {
            diags.Add(Diagnostic.Error(item, Codes.ReadsTarget, $"reads names entities only; '{text}' is {kind}"));
            return null;
        }
        var elsewhere = dot < 0
            ? table.Features.Where(x => x != target).Select(x => x.Entities.GetValueOrDefault(name)).FirstOrDefault(x => x != null)
            : null;
        string hint;
        if (elsewhere != null) hint = $"; '{name}' is an entity of feature '{elsewhere.Feature.Folder}', so write '{elsewhere.QualifiedName}'";
        else if (ReferenceRules.Suggest(name, target.Entities.Keys) is { } s) hint = $"; did you mean '{s}'?";
        else hint = target.Entities.Count > 0 ? $". Entities: {string.Join(", ", target.Entities.Keys)}" : "";
        diags.Add(Diagnostic.Error(item, Codes.ReadsTarget, $"'{name}' is not an entity of feature '{target.Folder}'{hint}"));
        return null;
    }

    static string? KindOf(LoadedModel model, SymbolTable table, FeatureSymbols f, string name)
    {
        if (f.Queries.ContainsKey(name)) return "a query";
        if ((f.App?["commands"] as YMap)?.KeyOf(name) != null) return "a command";
        if ((f.App?["contracts"] as YMap)?.KeyOf(name) != null) return "a contract";
        var ui = model.Features[table.Features.IndexOf(f)].Ui?.Root as YMap;
        if ((ui?["pages"] as YMap)?.KeyOf(name) != null) return "a page";
        foreach (var suffix in new[] { "List", "Detail", "Create" })
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal) && f.Entities.ContainsKey(name[..^suffix.Length]))
                return "a page";
        return null;
    }

    /// <summary>KARU823: with roles declared the query needs a permissions entry that lists a role; without roles a sql
    /// query cannot be declared. The shape and the roles of the entry are checked by <c>AccessRules</c>.</summary>
    static void CheckPermission(FeatureSymbols feature, List<string> roles, string name, YScalar key, List<Diagnostic> diags)
    {
        var permissions = feature.App!["permissions"] as YMap;
        if (roles.Count == 0)
        {
            diags.Add(Diagnostic.Error(key, Codes.SqlPermission,
                $"sql query '{name}' cannot be declared: sql queries need declared roles and a permission entry; add roles to app.yaml and {name}: [<Role>] under permissions"));
            return;
        }
        var entry = permissions?[name];
        if (entry == null)
            diags.Add(Diagnostic.Error(key, Codes.SqlPermission,
                $"sql query '{name}' has no permissions entry; a sql query needs an explicit entry such as {name}: [{roles[0]}]"));
        else if (entry is YSeq { Items.Count: 0 })
            diags.Add(Diagnostic.Error(key, Codes.SqlPermission,
                $"sql query '{name}' has a permissions entry that lists no role; list the roles that may run it, e.g. {name}: [{roles[0]}]"));
    }

    static void CheckShape(YScalar name, YMap q, List<Diagnostic> diags)
    {
        if (q["sql"] != null)
        {
            foreach (var k in YamlKeys)
                if (q.KeyOf(k) is { } at)
                    diags.Add(Diagnostic.Error(at, Codes.SqlQueryShape,
                        $"query '{name.Value}' has sql, so '{k}' does not apply: a sql query orders its rows in the SQL and takes no from, select, where or orderBy; give columns and reads instead"));
            return;
        }
        if (q["from"] == null && q["select"] == null)
        {
            diags.Add(Diagnostic.Error(name, Codes.SqlQueryShape,
                $"query '{name.Value}' needs either from and select, or sql (with columns and reads)"));
            return;
        }
        foreach (var (k, other) in new[] { ("from", "select"), ("select", "from") })
            if (q[k] != null && q[other] == null)
                diags.Add(Diagnostic.Error(name, Codes.SqlQueryShape,
                    $"query '{name.Value}' has '{k}' but no '{other}'; a query needs both from and select"));
        foreach (var k in SqlKeys)
            if (q.KeyOf(k) is { } at)
                diags.Add(Diagnostic.Error(at, Codes.SqlQueryShape,
                    $"query '{name.Value}' has '{k}', but columns, reads, unfiltered and maxRows apply to sql queries only; add sql: <File> or remove it"));
    }
}
