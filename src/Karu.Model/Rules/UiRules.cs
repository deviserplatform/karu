using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Checks the UI files (design D3) after the application rules: page names (KARU305, KARU505), page shape
/// (KARU403), default page names (KARU404), every query, entity, field and page a UI file names (KARU401, KARU402,
/// KARU405), every action hint's command (KARU406, checked whenever the feature's application file has no errors), and
/// the views of list pages and navigation items (add-views design D5: KARU305, KARU403, KARU407-409, KARU322, KARU323).
/// A feature whose application or UI file has any error gets no reference checks, and references into a
/// feature whose application file has errors are not reported, so one mistake does not cascade. The metamodel builder
/// relies on these rules: whatever passes here, it can resolve.</summary>
static class UiRules
{
    /// <summary>The declared pages of one feature's UI file (page name to body).</summary>
    sealed record FeatureUiFile(FeatureSymbols Symbols, LoadedFeature Loaded, YMap Root)
    {
        public YMap? Pages => Root["pages"] as YMap;
        public YMap? Page(string name) => Pages?[name] as YMap;
    }

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        if (!model.Features.Any(f => f.Ui?.Root is YMap)) return;
        var table = Symbols(model);
        // Files with errors before the UI rules run: YAML, schema and application-rule errors.
        var broken = diags.Where(d => d.Severity == Severity.Error).Select(d => d.File).ToHashSet();
        var files = new Dictionary<FeatureSymbols, FeatureUiFile>();
        for (var i = 0; i < model.Features.Count; i++)
            if (model.Features[i].Ui?.Root is YMap root)
                files[table.Features[i]] = new FeatureUiFile(table.Features[i], model.Features[i], root);

        bool AppValid(FeatureSymbols f) => !f.Incomplete && !broken.Contains(model.Features[table.Features.IndexOf(f)].App!.Path);
        bool UiValid(FeatureSymbols f) => !files.TryGetValue(f, out var u) || !broken.Contains(u.Loaded.Ui!.Path);
        var ctx = new Context(table, files, AppValid, UiValid, diags);

        foreach (var file in files.Values)
        {
            var named = new HashSet<string>();
            foreach (var (key, _) in file.Pages?.Entries ?? [])
            {
                if (NameRules.CheckPage(key, file.Symbols, diags)) named.Add(key.Value);
                foreach (var (view, _) in ((file.Page(key.Value)?["views"]) as YMap)?.Entries ?? [])
                    NameRules.CheckView(view, diags);
            }
            if (AppValid(file.Symbols)) CheckActionHints(ctx, file);
            if (!AppValid(file.Symbols) || !UiValid(file.Symbols)) continue;
            foreach (var (key, node) in file.Pages?.Entries ?? [])
                if (named.Contains(key.Value) && node is YMap page) CheckPage(ctx, file.Symbols, key, page);
            foreach (var group in (file.Root["navigation"] as YSeq)?.Items ?? [])
                foreach (var item in ((group as YMap)?["items"] as YSeq)?.Items ?? [])
                {
                    if (item is YScalar bare) CheckNavItem(ctx, file.Symbols, bare, entityItem: true);
                    else if (item is YMap m && m["page"] is YScalar page) CheckNavItem(ctx, file.Symbols, page, entityItem: false, m["view"] as YScalar);
                }
        }
    }

    sealed record Context(SymbolTable Table, Dictionary<FeatureSymbols, FeatureUiFile> Files,
        Func<FeatureSymbols, bool> AppValid, Func<FeatureSymbols, bool> UiValid, List<Diagnostic> Diags)
    {
        public void Error(YNode at, string code, string msg) => Diags.Add(Diagnostic.Error(at, code, msg));
    }

    /// <summary>The same per-feature symbols as <see cref="ReferenceRules"/>, collected without diagnostics (the
    /// application rules have already reported duplicates). Index i belongs to <c>model.Features[i]</c>.</summary>
    static SymbolTable Symbols(LoadedModel model)
    {
        var table = new SymbolTable();
        foreach (var lf in model.Features)
        {
            var app = lf.App?.Root as YMap;
            var f = new FeatureSymbols(lf.Folder, app);
            table.Features.Add(f);
            if (app == null) continue;
            foreach (var (key, body) in (app["entities"] as YMap)?.Entries ?? [])
                f.Entities.TryAdd(key.Value, new EntitySymbol(f, key, body as YMap));
            foreach (var (key, _) in (app["queries"] as YMap)?.Entries ?? [])
                if (!f.Entities.ContainsKey(key.Value)) f.Queries.TryAdd(key.Value, key);
        }
        return table;
    }

    // ---- pages ----

    /// <summary>KARU410 at <paramref name="at"/> when <paramref name="entity"/> is a child entity: it has no pages.</summary>
    static bool ChildHasNoPages(Context c, FeatureSymbols feature, string entity, YNode at)
    {
        if (!feature.Children.TryGetValue(entity, out var child)) return false;
        c.Error(at, Codes.UiChildEntity,
            $"'{entity}' is a child of {child.Root} and has no pages; show its collection on {child.Root}'s pages");
        return true;
    }

    /// <summary>The child entity a default page name (<c>CustomerAddressList</c>, Detail, Create) belongs to, or null.</summary>
    static string? ChildOfPageName(FeatureSymbols feature, string name) =>
        new[] { "List", "Detail", "Create" }.Select(suffix => DefaultPageEntity(feature, name, suffix))
            .FirstOrDefault(e => e != null && feature.Children.ContainsKey(e.Name))?.Name;

    static void CheckPage(Context c, FeatureSymbols feature, YScalar key, YMap page)
    {
        var name = key.Value;
        if (ChildOfPageName(feature, name) is { } childPage)
        {
            ChildHasNoPages(c, feature, childPage, key);
            return;
        }
        if (DefaultPageEntity(feature, name, "Create") is { } created)
        {
            c.Error(key, Codes.UiPageName,
                $"page '{name}' cannot be declared: the create page of '{created.Name}' is computed and follows the sections of '{created.Name}Detail'; declare the sections there");
            return;
        }
        if (page["template"] is not YScalar { Value: "list" or "detail" } template) return;   // reported by the schema check
        var list = template.Value == "list";
        if (!list && page.KeyOf("views") is { } viewsKey)
            c.Error(viewsKey, Codes.UiPageShape,
                $"page '{name}' is a detail page, and views belong to a list page; move 'views' to a list page or remove them");
        var hasGrid = page.KeyOf("grid") != null;
        var hasForm = page.KeyOf("form") != null;
        if (list && (!hasGrid || hasForm))
        {
            c.Error(key, Codes.UiPageShape, $"page '{name}' is a list page, and a list page declares 'grid', not 'form'" +
                (hasGrid ? "; remove 'form'" : hasForm ? "; replace 'form' with a 'grid' on a query" : "; add a 'grid' on a query"));
            return;
        }
        if (!list && (!hasForm || hasGrid))
        {
            c.Error(key, Codes.UiPageShape, $"page '{name}' is a detail page, and a detail page declares 'form', not 'grid'" +
                (hasForm ? "; remove 'grid'" : hasGrid ? "; replace 'grid' with a 'form' on an entity" : "; add a 'form' on an entity"));
            return;
        }
        if (list && DefaultPageEntity(feature, name, "Detail") is { } detailOf)
        {
            c.Error(key, Codes.UiPageName,
                $"page '{name}' overrides the detail page of '{detailOf.Name}', so it must use template detail with a form on '{detailOf.Name}'");
            return;
        }
        if (list && page["grid"] is YMap grid && CheckGrid(c, feature, key, grid, page) is { } scope && page["views"] is YMap views)
            CheckViews(c, name, scope, views);
        if (!list && page["form"] is YMap form) CheckForm(c, feature, key, form);
        if (page["related"] is YSeq related)
        {
            if (list) c.Error(related, Codes.UiPageShape, "Related tables belong to detail pages.");
            else CheckRelated(c, feature, key, page, related);
        }
    }

    static void CheckRelated(Context c, FeatureSymbols feature, YScalar page, YMap body, YSeq related)
    {
        if ((body["form"] as YMap)?["entity"] is not YScalar parentName
            || ReferenceRules.Resolve(c.Table, feature, parentName, "", null) is not { } parent) return;
        foreach (var block in related.Items.OfType<YMap>())
        {
            CheckGrid(c, feature, page, block, body);
            if (block["query"] is not YScalar name || block["parameter"] is not YScalar parameter
                || Split(c, feature, name, "related table") is not (var target, var local) || !c.AppValid(target)) continue;
            if ((target.App?["queries"] as YMap)?[local] is not YMap query) continue;
            if (query["sql"] is not null)
            {
                c.Error(name, Codes.UiPageShape, "Related tables require a YAML query.");
                continue;
            }
            var parameters = query["params"] as YMap;
            var binding = parameters?[parameter.Value] as YMap;
            var correct = binding?["ref"] is YScalar reference
                && ReferenceRules.Resolve(c.Table, target, reference, "", null)?.QualifiedName == parent.QualifiedName
                && binding["required"] is YScalar { Value: "true" };
            if (!correct) c.Error(parameter, Codes.UiPageShape, "The related parameter must be a required reference to the detail entity.");
            foreach (var (key, value) in parameters?.Entries ?? [])
                if (key.Value != parameter.Value && (value as YMap)?["required"] is YScalar { Value: "true" })
                    c.Error(parameter, Codes.UiPageShape, "A related query cannot require additional parameters.");
            if (query["from"] is YScalar from && ReferenceRules.Resolve(c.Table, target, from, "", null) is { } source
                && !Binds(query["where"], source, parameter.Value, parent.QualifiedName))
                c.Error(name, Codes.UiPageShape, "The related query must constrain its parent reference to the bound parameter.");
        }

        bool Binds(YNode? node, EntitySymbol source, string parameter, string parent)
        {
            if (node is not YMap map) return false;
            if (map["all"] is YSeq all && all.Items.Any(item => Binds(item, source, parameter, parent))) return true;
            bool ParentField(string field) => source.Fields?[field] is YMap definition && definition["ref"] is YScalar reference
                && ReferenceRules.Resolve(c.Table, source.Feature, reference, "", null)?.QualifiedName == parent;
            if (map["field"] is YScalar field && map["op"] is YScalar { Value: "eq" }
                && (map["value"] as YMap)?["param"] is YScalar p && p.Value == parameter && ParentField(field.Value)) return true;
            return map.Entries.Any(entry => (entry.Value as YMap)?["param"] is YScalar p && p.Value == parameter && ParentField(entry.Key.Value));
        }
    }

    /// <summary>The entity of the feature whose computed page <paramref name="name"/> is (Product for ProductList).</summary>
    static EntitySymbol? DefaultPageEntity(FeatureSymbols feature, string name, string suffix) =>
        name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal)
            ? feature.Entities.GetValueOrDefault(name[..^suffix.Length])
            : null;

    /// <summary>The user filters of a list page whose grid query and source resolved: every listed path in order, and
    /// the terminal of each one that resolved to a field a user may filter on (failed ones are missing).</summary>
    sealed record GridScope(List<string> Filters, Dictionary<string, Terminal> Resolved);

    static GridScope? CheckGrid(Context c, FeatureSymbols feature, YScalar pageKey, YMap grid, YMap pageBody)
    {
        if (grid["query"] is not YScalar queryNode) return null;   // reported by the schema check
        var page = pageKey.Value;
        var where = $"the grid of page '{page}'";
        if (Split(c, feature, queryNode, where) is not (var target, var name) || !c.AppValid(target)) return null;
        if (!target.Queries.ContainsKey(name))
        {
            ReportQuery(c, feature, target, queryNode, name, where);
            return null;
        }
        var query = (YMap)((YMap)target.App!["queries"]!)[name]!;
        if (query["sql"] != null)
        {
            CheckReportGrid(c, feature, pageKey, grid, pageBody, query, queryNode);
            return null;
        }
        if (query["from"] is not YScalar from || ReferenceRules.Resolve(c.Table, target, from, "", null) is not { } source) return null;
        var select = ((query["select"] as YSeq)?.Items ?? []).OfType<YScalar>().Select(s => s.Value).ToList();

        if (DefaultPageEntity(feature, page, "List") is { } listOf && listOf != source)
            c.Error(pageKey, Codes.UiPageName,
                $"page '{page}' overrides the list page of '{listOf.Name}' and needs a query from '{listOf.Name}', but query '{queryNode.Value}' is from '{Show(feature, source)}'");

        foreach (var col in ((grid["columns"] as YSeq)?.Items ?? []).OfType<YScalar>())
            if (!select.Contains(col.Value))
            {
                var s = Suggest(col.Value, select);
                c.Error(col, Codes.UiFieldUnresolved,
                    $"column '{col.Value}' of page '{page}' is not selected by query '{queryNode.Value}'" +
                    (s != null ? $"; did you mean '{s}'?" : "") + $". Select paths: {string.Join(", ", select)}");
            }

        var scope = new GridScope([], []);
        foreach (var filter in ((grid["userFilters"] as YSeq)?.Items ?? []).OfType<YScalar>())
        {
            scope.Filters.Add(filter.Value);
            var last = filter.Value.Split('.')[^1];
            if (last == "deletedAt")
            {
                ReportPlatformFilter(c, filter, page);
                continue;
            }
            var t = QueryRules.ResolvePath(c.Table, source, filter, where, c.Diags, Codes.UiFieldUnresolved);
            if (t is { Type: FieldType.Id }) ReportPlatformFilter(c, filter, page);
            else if (t is { } ok) scope.Resolved.TryAdd(filter.Value, ok);
        }
        return scope;
    }

    /// <summary>A grid on a sql query (design D12): a report. Columns are checked against the query's <c>columns</c>
    /// (KARU402); user filters, views and the name <c>&lt;Entity&gt;List</c> are KARU411 (a sql query has no records).</summary>
    static void CheckReportGrid(Context c, FeatureSymbols feature, YScalar pageKey, YMap grid, YMap pageBody, YMap query, YScalar queryNode)
    {
        var page = pageKey.Value;
        var columns = ((query["columns"] as YMap)?.Entries ?? []).Select(e => e.Key.Value).ToList();
        foreach (var col in ((grid["columns"] as YSeq)?.Items ?? []).OfType<YScalar>())
            if (!columns.Contains(col.Value))
            {
                var s = Suggest(col.Value, columns);
                c.Error(col, Codes.UiFieldUnresolved,
                    $"column '{col.Value}' of page '{page}' is not a column of sql query '{queryNode.Value}'" +
                    (s != null ? $"; did you mean '{s}'?" : "") + $". Columns: {string.Join(", ", columns)}");
            }
        if (grid.KeyOf("userFilters") is { } filters)
            c.Error(filters, Codes.UiReportGrid,
                $"the grid of page '{page}' is on sql query '{queryNode.Value}', and a sql query takes no user filters; filter it with a parameter");
        if (pageBody.KeyOf("views") is { } views)
            c.Error(views, Codes.UiReportGrid,
                $"page '{page}' is a report on sql query '{queryNode.Value}', and a report page has no views; remove 'views'");
        if (DefaultPageEntity(feature, page, "List") is { } listOf)
            c.Error(pageKey, Codes.UiReportGrid,
                $"page '{page}' is the list page of '{listOf.Name}', which needs a YAML query from '{listOf.Name}', but query '{queryNode.Value}' is a sql query; a sql query needs a page of its own name");
    }

    // ---- views ----

    const string ViewParamText = "views take no parameters; write a value instead";

    /// <summary>Design D5 steps 3 and 4: every path a view compares is one of the page's user filters (KARU408) and
    /// every operator is one <see cref="FilterOps.ForView"/> offers for it (KARU409); a view on a user filter that
    /// failed itself is skipped. Only a view with no such error gets its values checked (KARU322, KARU323), so a view
    /// with errors never reaches the builder.</summary>
    static void CheckViews(Context c, string page, GridScope scope, YMap views)
    {
        foreach (var (key, node) in views.Entries)
        {
            if (node is not YMap view || view["where"] is not { } where) continue;   // reported by the schema check
            var ctx = $"view '{key.Value}' of page '{page}'";
            var before = c.Diags.Count;
            var skip = false;
            WalkView(c, ctx, page, scope, where, ref skip);
            if (skip || c.Diags.Count > before) continue;
            QueryRules.ReadCondition(where, p => scope.Resolved.TryGetValue(p.Value, out var t) ? t : null, ctx, c.Diags, ViewParamText);
        }
    }

    /// <summary>Walks a view condition like <see cref="QueryRules.ReadCondition"/> reads it: <c>all</c>, <c>any</c>,
    /// <c>not</c>, the compare form, and the shorthand (a list value is <c>in</c>, any other <c>eq</c>).</summary>
    static void WalkView(Context c, string ctx, string page, GridScope scope, YNode node, ref bool skip)
    {
        if (node is not YMap m) return;   // reported by the schema check
        if ((m["all"] as YSeq ?? m["any"] as YSeq) is { } items)
        {
            foreach (var item in items.Items) WalkView(c, ctx, page, scope, item, ref skip);
            return;
        }
        if (m.KeyOf("not") != null)
        {
            if (m["not"] is { } inner) WalkView(c, ctx, page, scope, inner, ref skip);
            return;
        }
        if (m.KeyOf("field") != null)
        {
            if (m["field"] is YScalar path && m["op"] is YScalar op) CheckViewCompare(c, ctx, page, scope, path, op.Value, op, ref skip);
            return;
        }
        foreach (var (key, value) in m.Entries)
            CheckViewCompare(c, ctx, page, scope, key, value is YSeq ? FilterOps.In : FilterOps.Eq, key, ref skip);
    }

    static void CheckViewCompare(Context c, string ctx, string page, GridScope scope, YScalar pathNode, string op, YScalar at, ref bool skip)
    {
        var path = pathNode.Value;
        if (!scope.Filters.Contains(path))
        {
            if (scope.Filters.Count == 0)
            {
                c.Error(pathNode, Codes.UiViewField,
                    $"{ctx} compares '{path}', but page '{page}' declares no userFilters, and a view may use only the page's user filters; add '{path}' to its userFilters");
                return;
            }
            var s = Suggest(path, scope.Filters);
            c.Error(pathNode, Codes.UiViewField,
                $"{ctx} compares '{path}', which is not a user filter of the page" + (s != null ? $"; did you mean '{s}'? " : ". ") +
                $"Views of page '{page}' may use only its user filters {And(scope.Filters)}");
            return;
        }
        if (!scope.Resolved.TryGetValue(path, out var t))
        {
            skip = true;   // the user filter itself is reported
            return;
        }
        var ops = FilterOps.ForView(t.Type, t.Required);
        if (ops.Contains(op)) return;
        if (t.Type == FieldType.Ref)
        {
            var on = t.Required ? "" : $"; on '{path}' itself a view can only use isNull";
            c.Error(at, Codes.UiViewOperator, op == FilterOps.IsNull
                ? $"{ctx} uses 'isNull' on '{path}', a required reference, which is never empty, so views offer no operators on it; " +
                  $"use a user filter on a field of the referenced entity instead, such as '{path}.name'"
                : $"{ctx} compares the reference '{path}' with '{op}', but a view cannot compare a reference with a record id " +
                  $"(ids are not written in YAML); add a user filter on a field of the referenced entity, such as '{path}.name', and use it in the view{on}");
            return;
        }
        c.Error(at, Codes.UiViewOperator,
            $"{ctx} uses '{op}' on '{path}', which the user filters of page '{page}' do not offer for this field; " +
            (ops.Count > 0 ? $"the operators for '{path}' are {And(ops)}" : $"views offer no operators on '{path}'"));
    }

    /// <summary>"a, b and c".</summary>
    static string And(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Join("", items) : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    static void ReportPlatformFilter(Context c, YScalar filter, string page) =>
        c.Error(filter, Codes.UiFieldUnresolved,
            $"'{filter.Value}' cannot be a user filter of page '{page}': id and deletedAt are managed by the platform; filter on a declared field instead");

    static void ReportQuery(Context c, FeatureSymbols from, FeatureSymbols target, YScalar node, string name, string where)
    {
        var text = node.Value;
        if (target.Entities.ContainsKey(name))
        {
            var queries = QueriesFrom(c.Table, target, target.Entities[name]);
            c.Error(node, Codes.UiReferenceUnresolved,
                $"{where} names '{text}', which is an entity; a grid takes a query" +
                (queries.Count > 0 ? $". Queries from '{name}': {string.Join(", ", queries)}" : $". Declare a query from '{name}' in the application file"));
            return;
        }
        var dotted = text.Contains('.');
        var elsewhere = dotted ? null : c.Table.Features.FirstOrDefault(f => f != target && f.Queries.ContainsKey(name));
        string hint;
        if (elsewhere != null) hint = $"; '{name}' is a query of feature '{elsewhere.Qualifier}', so write '{elsewhere.Qualifier}.{name}'";
        else
        {
            var s = Suggest(name, target.Queries.Keys);
            hint = s != null ? $"; did you mean '{(dotted ? target.Qualifier + "." : "")}{s}'?"
                : target.Queries.Count > 0 ? $". Queries: {string.Join(", ", target.Queries.Keys)}" : "";
        }
        c.Error(node, Codes.UiReferenceUnresolved, $"{where} names query '{text}', but feature '{target.Qualifier}' has no query '{name}'{hint}");
    }

    static List<string> QueriesFrom(SymbolTable table, FeatureSymbols feature, EntitySymbol entity) =>
        feature.Queries.Keys.Where(q =>
            ((feature.App?["queries"] as YMap)?[q] as YMap)?["from"] is YScalar from &&
            ReferenceRules.Resolve(table, feature, from, "", null) == entity).ToList();

    static void CheckForm(Context c, FeatureSymbols feature, YScalar pageKey, YMap form)
    {
        if (form["entity"] is not YScalar entityNode) return;   // reported by the schema check
        var page = pageKey.Value;
        var where = $"the form of page '{page}'";
        if (Split(c, feature, entityNode, where) is not (var target, var name) || !c.AppValid(target)) return;
        var text = entityNode.Value;
        if (target.Entities.ContainsKey(name) && ChildHasNoPages(c, target, name, entityNode)) return;
        if (!target.Entities.TryGetValue(name, out var entity))
        {
            if (target.Queries.ContainsKey(name))
            {
                c.Error(entityNode, Codes.UiReferenceUnresolved, $"{where} names '{text}', which is a query; a form takes an entity");
                return;
            }
            var s = Suggest(name, target.Entities.Keys);
            c.Error(entityNode, Codes.UiReferenceUnresolved,
                $"{where} names entity '{text}', but feature '{target.Qualifier}' has no entity '{name}'" +
                (s != null ? $"; did you mean '{(text.Contains('.') ? target.Qualifier + "." : "")}{s}'?"
                    : target.Entities.Count > 0 ? $". Entities: {string.Join(", ", target.Entities.Keys)}" : ""));
            return;
        }
        if (target != feature)
        {
            c.Error(pageKey, Codes.UiPageName,
                $"detail page '{page}' shows '{entity.QualifiedName}', an entity of feature '{target.Qualifier}'; a detail page shows an entity of its own feature, so declare it in {target.Folder}.ui.yaml");
            return;
        }
        if (page != entity.Name + "Detail")
        {
            c.Error(pageKey, Codes.UiPageName,
                $"page '{page}' is a detail page of '{entity.Name}', and the detail page of '{entity.Name}' is named '{entity.Name}Detail'; rename the page");
            return;
        }

        var declared = entity.Fields?.Entries.Select(e => e.Key.Value).ToList() ?? [];
        var seen = new Dictionary<string, string>();
        foreach (var sectionNode in (form["sections"] as YSeq)?.Items ?? [])
        {
            if (sectionNode is not YMap section) continue;
            var title = (section["title"] as YScalar)?.Value ?? "";
            foreach (var field in ((section["fields"] as YSeq)?.Items ?? []).OfType<YScalar>())
            {
                var f = field.Value;
                if (f is "id" or "deletedAt")
                {
                    c.Error(field, Codes.UiFieldUnresolved,
                        $"section '{title}' of page '{page}' lists '{f}', but '{f}' is provided by the platform and is not a declared field of '{entity.Name}'");
                    continue;
                }
                if (!declared.Contains(f))
                {
                    var s = Suggest(f, declared);
                    c.Error(field, Codes.UiFieldUnresolved,
                        $"section '{title}' of page '{page}' lists '{f}', but entity '{entity.Name}' has no field '{f}'" +
                        (s != null ? $"; did you mean '{s}'?" : $". Fields: {string.Join(", ", declared)}"));
                    continue;
                }
                if (seen.TryGetValue(f, out var first))
                    c.Error(field, Codes.UiFieldTwice,
                        $"'{f}' is already in section '{first}' of page '{page}'; a field appears in one section only");
                else seen[f] = title;
            }
        }
    }

    // ---- action hints ----

    static readonly System.Text.RegularExpressions.Regex CommandName = new("^[A-Z][A-Za-z0-9]*$");

    /// <summary>KARU406: every <c>actions</c> key names a command of the same feature's application file, an explicit
    /// standard command (kind) included. Runs only when that application file has no errors (it does not depend on the
    /// rest of the UI file); keys that are not PascalCase are left to the schema check.</summary>
    static void CheckActionHints(Context c, FeatureUiFile file)
    {
        if (file.Root["actions"] is not YMap actions) return;
        var commands = ((file.Symbols.App?["commands"] as YMap)?.Entries ?? []).Select(e => e.Key.Value).Distinct().ToList();
        var feature = file.Symbols.Qualifier;
        foreach (var (key, _) in actions.Entries)
        {
            var name = key.Value;
            if (!CommandName.IsMatch(name) || commands.Contains(name)) continue;
            string hint;
            if (Suggest(name, commands) is { } s) hint = $"; did you mean '{s}'?";
            else if (commands.Count > 0) hint = $". Commands: {string.Join(", ", commands)}";
            else hint = $"; feature '{feature}' declares no commands, so declare '{name}' under commands in {file.Loaded.Folder}.app.yaml or remove the hint";
            var what = file.Symbols.Entities.ContainsKey(name) ? $"an entity, not a command of feature '{feature}'" : $"no command of feature '{feature}'";
            c.Error(key, Codes.UiActionUnresolved, $"action hint '{name}' names {what}{hint}");
        }
    }

    // ---- navigation ----

    /// <summary>Accepts exactly what the builder resolves: a declared page of the target feature, a computed page
    /// (&lt;Entity&gt;List, &lt;Entity&gt;Create), or, for a bare item only, an entity (its list page). Detail pages
    /// are rejected because they need a record.</summary>
    static void CheckNavItem(Context c, FeatureSymbols feature, YScalar node, bool entityItem, YScalar? view = null)
    {
        var text = node.Value;
        var where = entityItem ? $"navigation item '{text}'" : $"navigation item {{ page: {text} }}";
        if (Split(c, feature, node, where) is not (var target, var name) || !c.AppValid(target) || !c.UiValid(target)) return;
        var file = c.Files.GetValueOrDefault(target);
        var declared = file?.Page(name);
        if (declared == null && file?.Pages?.KeyOf(name) == null
            && (ChildOfPageName(target, name) ?? (target.Children.ContainsKey(name) ? name : null)) is { } childItem)
        {
            ChildHasNoPages(c, target, childItem, node);
            return;
        }
        if (declared != null || file?.Pages?.KeyOf(name) != null)
        {
            if (declared?["template"] is YScalar { Value: "detail" })
                ReportDetailItem(c, node, name, (declared["form"] as YMap)?["entity"] is YScalar e ? e.Value.Split('.')[^1] : null);
            else if (view != null) CheckNavView(c, text, name, view, declared?["views"] as YMap, "");
            return;
        }
        if (DefaultPageEntity(target, name, "List") != null)
        {
            if (view != null)
                CheckNavView(c, text, name, view, null, $"; '{name}' is a computed list page, so declare it under pages in {target.Folder}.ui.yaml with a grid, userFilters and views to add one");
            return;
        }
        if (DefaultPageEntity(target, name, "Create") != null)
        {
            if (view != null) CheckNavView(c, text, name, view, null, $"; '{name}' is a create page, and views belong to a list page");
            return;
        }
        if (DefaultPageEntity(target, name, "Detail") is { } detailOf)
        {
            ReportDetailItem(c, node, name, detailOf.Name);
            return;
        }
        if (target.Entities.ContainsKey(name))
        {
            if (entityItem) return;
            c.Error(node, Codes.UiReferenceUnresolved,
                $"{where} names entity '{name}', not a page; write '{text}' for its list page, or {{ page: {name}List }}");
            return;
        }
        var pages = (file?.Pages?.Entries.Select(e => e.Key.Value) ?? [])
            .Concat(target.Entities.Keys.SelectMany(e => new[] { e + "List", e + "Create" }))
            .Distinct().ToList();
        var candidates = entityItem ? pages.Concat(target.Entities.Keys).ToList() : pages;
        var s = Suggest(name, candidates);
        var qualifier = text.Contains('.') ? target.Qualifier + "." : "";
        c.Error(node, Codes.UiReferenceUnresolved,
            $"{where} names no {(entityItem ? "page or entity" : "page")} of feature '{target.Qualifier}'" +
            (s != null ? $"; did you mean '{qualifier}{s}'?" : pages.Count > 0 ? $". Pages: {string.Join(", ", pages)}" : ""));
    }

    /// <summary>KARU407: the <c>view</c> of a navigation item names a view declared on its page.</summary>
    static void CheckNavView(Context c, string pageText, string page, YScalar view, YMap? views, string noViewsHint)
    {
        var where = $"navigation item {{ page: {pageText}, view: {view.Value} }}";
        var names = views?.Entries.Select(e => e.Key.Value).ToList() ?? [];
        if (names.Contains(view.Value)) return;
        if (names.Count == 0)
        {
            c.Error(view, Codes.UiViewUnresolved,
                $"{where} names view '{view.Value}', but page '{page}' declares no views" +
                (noViewsHint != "" ? noViewsHint : $"; declare '{view.Value}' under 'views' of page '{page}'"));
            return;
        }
        var s = Suggest(view.Value, names);
        c.Error(view, Codes.UiViewUnresolved,
            $"{where} names no view '{view.Value}' of page '{page}'" + (s != null ? $"; did you mean '{s}'? " : ". ") +
            $"Views: {string.Join(", ", names)}");
    }

    static void ReportDetailItem(Context c, YScalar node, string name, string? entity) =>
        c.Error(node, Codes.UiPageShape,
            $"'{name}' is a detail page; a detail page opens from a record and cannot be a navigation item" +
            (entity != null ? $". Link '{entity}List' instead" : ""));

    // ---- helpers ----

    /// <summary>Splits <c>Name</c> or <c>Feature.Name</c> into the target feature and the name; reports an unknown
    /// feature (KARU401) and returns null.</summary>
    static (FeatureSymbols Target, string Name)? Split(Context c, FeatureSymbols from, YScalar node, string where)
    {
        var text = node.Value;
        var dot = text.IndexOf('.');
        if (dot < 0) return (from, text);
        var qualifier = text[..dot];
        var name = text[(dot + 1)..];
        var target = c.Table.Find(qualifier);
        if (target != null) return (target, name);
        var s = Suggest(qualifier, c.Table.Features.Select(f => f.Qualifier));
        c.Error(node, Codes.UiReferenceUnresolved,
            $"{where} names '{text}', but there is no feature '{qualifier}'" +
            (s != null ? $"; did you mean '{s}.{name}'?" : $". Features: {string.Join(", ", c.Table.Features.Select(f => f.Qualifier))}"));
        return null;
    }

    static string Show(FeatureSymbols from, EntitySymbol e) => e.Feature == from ? e.Name : e.QualifiedName;

    /// <summary>The did-you-mean helper of <see cref="ReferenceRules.Suggest"/>, falling back to the one candidate that
    /// starts with the input (warranty → warrantyMonths).</summary>
    static string? Suggest(string input, IEnumerable<string> candidates)
    {
        var list = candidates.ToList();
        if (ReferenceRules.Suggest(input, list) is { } s) return s;
        if (input.Length < 3) return null;
        var prefixed = list.Where(x => x != input && x.StartsWith(input, StringComparison.OrdinalIgnoreCase)).ToList();
        return prefixed.Count == 1 ? prefixed[0] : null;
    }
}
