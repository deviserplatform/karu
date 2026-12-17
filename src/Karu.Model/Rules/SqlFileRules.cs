using System.Text.RegularExpressions;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Sql;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Rules for the <c>.sql</c> files of sql queries (design D7): a file for every declared dialect, one read
/// statement, <c>@name</c> against the declared parameters, tables against <c>reads</c>, and unused files (KARU604).
/// Lexical checks only (<see cref="SqlText"/>). Work on the loaded YAML: unresolved <c>reads</c> items and missing
/// <c>columns</c>/<c>reads</c> are reported by the sql query rules, not here.</summary>
static class SqlFileRules
{
    static readonly Regex FileName = new(@"^(?<base>[A-Z][A-Za-z0-9]*)\.(?<dialect>[a-z]+)\.sql$", RegexOptions.Compiled);

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var declared = DatasourceRules.DeclaredDialects(model.Datasources);
        var supported = DatasourceRules.SupportedList.Split(", ");
        var symbols = CommandRules.Symbols(model);
        var tables = TableMap(symbols);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var feature = model.Features[i];
            if (feature.App is not { Root: YMap root } app || CommandRules.HasStructuralErrors(app.Path, diags)) continue;
            var named = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (key, node) in (root["queries"] as YMap)?.Entries ?? [])
                if (node is YMap q && q["sql"] is YScalar file)
                {
                    named.Add(file.Value);
                    CheckQuery(model, feature, symbols, symbols.Features[i], key, q, file, declared, supported, tables, diags);
                }
            CheckStray(feature, named, declared, diags);
        }
    }

    /// <summary>Application table name to its entity; a clash between entities is reported elsewhere (first wins).</summary>
    static Dictionary<string, EntitySymbol> TableMap(SymbolTable symbols)
    {
        var map = new Dictionary<string, EntitySymbol>(StringComparer.Ordinal);
        foreach (var f in symbols.Features)
            foreach (var e in f.Entities.Values)
            {
                string table;
                try { table = Naming.Table(f.Folder, e.Name); }
                catch (ArgumentException) { continue; }   // a reserved or invalid name is reported by the name rules
                map.TryAdd(table, e);
            }
        return map;
    }

    /// <summary>The dialect SQL Server's data sources refuse with KARU727 instead of asking for a file.</summary>
    const string NotYet = "sqlserver";

    static void CheckQuery(LoadedModel model, LoadedFeature feature, SymbolTable symbols, FeatureSymbols from, YScalar queryKey, YMap q,
        YScalar sqlKey, IReadOnlyList<string> declared, string[] supported, Dictionary<string, EntitySymbol> tables, List<Diagnostic> diags)
    {
        var query = queryKey.Value;
        var paramKeys = (q["params"] as YMap)?.Entries.Select(e => e.Key).ToList() ?? [];
        var reads = new List<(YScalar Item, EntitySymbol? Entity)>();
        foreach (var item in (q["reads"] as YSeq)?.Items.OfType<YScalar>() ?? [])
            reads.Add((item, ReferenceRules.Resolve(symbols, from, item, "reads", null)));
        // Without a reads key the sql query rules report KARU326; checking tables against a missing list would only
        // repeat it once per table.
        HashSet<EntitySymbol>? readEntities = q["reads"] is YSeq ? reads.Where(r => r.Entity != null).Select(r => r.Entity!).ToHashSet() : null;
        var named = new HashSet<EntitySymbol>();
        var anyFile = false;

        foreach (var source in DatasourceRules.NamesOf(model.Datasources, NotYet))
            diags.Add(Diagnostic.Error(queryKey, Codes.NotYetOnDialect,
                $"sql query '{query}' cannot run on {NotYet} data source '{source}' yet: sql queries on SQL Server come in a later Karu release"));

        foreach (var dialect in declared.Where(d => d != NotYet && supported.Contains(d)))
        {
            var name = $"{sqlKey.Value}.{dialect}.sql";
            if (!feature.SqlFiles.TryGetValue(name, out var file))
            {
                var sources = (model.Datasources?.Root as YMap)?.Entries
                    .Where(e => (e.Value as YMap)?["dialect"] is YScalar d && d.Value == dialect)
                    .Select(e => $"'{e.Key.Value}'").ToList() ?? [];
                diags.Add(Diagnostic.Error(sqlKey, Codes.SqlFile,
                    $"features/{feature.Folder}/{name} is missing for data source{(sources.Count == 1 ? "" : "s")} {string.Join(", ", sources)}; " +
                    $"a sql query needs one file for every dialect that infra/datasources.yaml declares"));
                continue;
            }
            anyFile = true;
            CheckFile(file, name, query, paramKeys, readEntities, tables, named, diags);
        }

        if (anyFile)
            foreach (var (item, entity) in reads)
                if (entity != null && !named.Contains(entity))
                    diags.Add(Diagnostic.Warning(item, Codes.SqlFile,
                        $"reads lists '{entity.QualifiedName}', but no file of '{query}' names its table '{TableOf(entity)}'; remove it from reads"));
    }

    static string TableOf(EntitySymbol e) => Naming.Table(e.Feature.Folder, e.Name);

    static void CheckFile(LoadedSqlFile file, string name, string query, List<YScalar> paramKeys, HashSet<EntitySymbol>? readEntities,
        Dictionary<string, EntitySymbol> tables, HashSet<EntitySymbol> named, List<Diagnostic> diags)
    {
        var scan = SqlText.Scan(file.Text);
        void Add(int line, int col, string message) =>
            diags.Add(new Diagnostic(file.Path, line, col, Severity.Error, Codes.SqlFile, message));

        if (scan.Statements.Count == 0)
            Add(1, 1, $"{name} holds no statement; a sql query is one select or with statement");
        else
        {
            var first = scan.Statements[0];
            if (first.FirstWord is not ("select" or "with"))
                Add(first.Line, first.Col,
                    $"a sql query starts with select or with, but this statement starts with '{first.FirstWord}'; the file is read-only SQL");
            if (scan.Statements.Count > 1)
            {
                var second = scan.Statements[1];
                Add(second.Line, second.Col,
                    $"{name} holds more than one statement; a sql query is one select, so remove everything after the first ';'");
            }
        }

        var declaredNames = paramKeys.Select(k => k.Value).ToList();
        foreach (var p in scan.Parameters)
            if (!declaredNames.Contains(p.Name))
            {
                var s = ReferenceRules.Suggest(p.Name, declaredNames);
                Add(p.Line, p.Col, $"'{p.Name}' is not a parameter of '{query}'" +
                    (s != null ? $"; did you mean '{s}'?"
                        : declaredNames.Count > 0 ? $". Parameters: {string.Join(", ", declaredNames)}" : "; the query declares no parameters"));
            }
        var used = scan.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var key in paramKeys.Where(k => !used.Contains(k.Value)))
            diags.Add(Diagnostic.Error(key, Codes.SqlFile, $"{name} does not use the parameter '{key.Value}'; use @{key.Value} in the SQL or remove the parameter"));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in scan.Identifiers)
        {
            if (w.Name.StartsWith("karu_", StringComparison.Ordinal))
            {
                if (seen.Add(w.Name))
                    Add(w.Line, w.Col, $"'{w.Name}' is a platform table; a sql query does not read platform tables");
                continue;
            }
            if (!tables.TryGetValue(w.Name, out var entity)) continue;
            named.Add(entity);
            if (readEntities != null && !readEntities.Contains(entity) && seen.Add(w.Name))
                Add(w.Line, w.Col,
                    $"{name} reads '{w.Name}' (entity '{entity.QualifiedName}'), which reads of '{query}' does not list; add {entity.QualifiedName} to reads");
        }
    }

    static void CheckStray(LoadedFeature feature, HashSet<string> named, IReadOnlyList<string> declared, List<Diagnostic> diags)
    {
        foreach (var (name, file) in feature.SqlFiles)
        {
            var m = FileName.Match(name);
            if (!m.Success) continue;
            var dialect = m.Groups["dialect"].Value;
            if (declared.Count > 0 && !declared.Contains(dialect))
                diags.Add(Diagnostic.FileWarning(file.Path, Codes.StrayFile,
                    $"'{name}' is ignored: '{dialect}' is not a dialect that infra/datasources.yaml declares ({string.Join(", ", declared)})"));
            else if (!named.Contains(m.Groups["base"].Value))
                diags.Add(Diagnostic.FileWarning(file.Path, Codes.StrayFile,
                    $"'{name}' is ignored: no sql query names '{m.Groups["base"].Value}'"));
        }
    }
}
