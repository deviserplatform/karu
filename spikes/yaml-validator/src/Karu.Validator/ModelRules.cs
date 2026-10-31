namespace Karu.Validator;

public sealed class Element
{
    public required string Name { get; init; }
    public required string Kind { get; init; }       // entity | query | event | command | contract | page
    public required Feature Feature { get; init; }
    public required YScalar Key { get; init; }
    public YMap? Body { get; init; }
    public string? ContractKind => Kind == "contract" ? (Body?["kind"] as YScalar)?.Value : null;
    public override string ToString() => $"{Feature.Name}.{Name}";
}

public sealed class Feature
{
    public required string Folder { get; init; }
    public required string Name { get; init; }      // PascalCase of the folder: orders -> Orders
    public YamlFile? App { get; set; }
    public YamlFile? Ui { get; set; }
    public Dictionary<string, Element> Elements { get; } = new();
    /// <summary>A file of this feature could not be parsed: unresolved references into it would only be noise.</summary>
    public bool Incomplete => App is { Root: null } || Ui is { Root: null };
}

public sealed class Model
{
    public YamlFile? Manifest { get; set; }
    public List<Feature> Features { get; } = new();
    public HashSet<string> Roles { get; } = new();
    public Feature? FindFeature(string name) => Features.FirstOrDefault(f => f.Name == name);
}

/// <summary>Cross-file rules the schema cannot express: references, layer rules, duplicate names, contract kinds.</summary>
public sealed class ModelRules(Model model, List<Diagnostic> diags)
{
    static readonly string[] ThemeTemplates = ["list", "detail", "form", "dashboard"];   // hard-coded "theme" for the spike

    static YMap? M(YNode? n) => n as YMap;
    static YSeq? S(YNode? n) => n as YSeq;
    static YScalar? T(YNode? n) => n is YScalar s && s.Value.Length > 0 ? s : null;
    static IEnumerable<KeyValuePair<YScalar, YNode>> Entries(YNode? n) => M(n)?.Entries ?? Enumerable.Empty<KeyValuePair<YScalar, YNode>>();
    static IEnumerable<YScalar> Scalars(YNode? n) => (S(n)?.Items ?? new List<YNode>()).Select(T).OfType<YScalar>();

    static readonly Dictionary<string, string> Sections = new()
    {
        ["entities"] = "entity", ["queries"] = "query", ["events"] = "event", ["commands"] = "command", ["contracts"] = "contract",
    };

    // ---------- symbol table ----------

    public void CollectSymbols()
    {
        foreach (var f in model.Features)
        {
            if (f.App?.Root is YMap app)
                foreach (var (section, kind) in Sections)
                    foreach (var (key, body) in Entries(app[section]))
                        Add(f, new Element { Name = key.Value, Kind = kind, Feature = f, Key = key, Body = M(body) });
            if (f.Ui?.Root is YMap ui)
                foreach (var (key, body) in Entries(ui["pages"]))
                    Add(f, new Element { Name = key.Value, Kind = "page", Feature = f, Key = key, Body = M(body) });
        }
    }

    void Add(Feature f, Element e)
    {
        if (f.Elements.TryGetValue(e.Name, out var first))
        {
            diags.Add(Diagnostic.Error(e.Key, "KARU502",
                $"the name '{e.Name}' is used twice in feature '{f.Name}': as {first.Kind} ({first.Key.File}:{first.Key.Line}) and as {e.Kind}. " +
                "References are by name, so names must be unique within a feature"));
            return;
        }
        f.Elements[e.Name] = e;
    }

    // ---------- resolution ----------

    enum Layer { App, Ui, Manifest }

    Element? Resolve(YScalar? r, Feature? from, Layer layer, string[] expected, string context, bool fromEntity = false)
    {
        if (r == null) return null;
        var text = r.Value;
        Feature? target = from;
        var name = text;
        var dot = text.IndexOf('.');
        if (dot > 0)
        {
            var fname = text[..dot];
            name = text[(dot + 1)..];
            target = model.FindFeature(fname);
            if (target == null)
            {
                var s = SchemaCheck.Suggest(fname, model.Features.Select(x => x.Name));
                diags.Add(Diagnostic.Error(r, "KARU302",
                    $"{context} refers to '{text}', but there is no feature named '{fname}'." +
                    (s != null ? $" Did you mean '{s}.{name}'?" : "") +
                    $" Features: {string.Join(", ", model.Features.Select(x => x.Name))}"));
                return null;
            }
        }
        if (target == null) return null;
        if (!target.Elements.TryGetValue(name, out var el))
        {
            if (target.Incomplete) return null;
            var want = string.Join(" or ", expected);
            var hint = "";
            var elsewhere = model.Features.Where(x => x != target).Select(x => x.Elements.GetValueOrDefault(name))
                .FirstOrDefault(x => x != null && expected.Contains(x.Kind));
            if (elsewhere != null && dot < 0)
                hint = $" '{name}' exists in feature '{elsewhere.Feature.Name}': write '{elsewhere}'.";
            else
            {
                var s = SchemaCheck.Suggest(name, target.Elements.Values.Where(x => expected.Contains(x.Kind)).Select(x => x.Name));
                if (s != null) hint = $" Did you mean '{(dot > 0 ? target.Name + "." : "")}{s}'?";
            }
            diags.Add(Diagnostic.Error(r, "KARU301",
                $"{context} refers to '{text}', but there is no {want} named '{name}' in feature '{target.Name}'.{hint}"));
            return null;
        }
        if (layer == Layer.App && el.Kind == "page")
        {
            diags.Add(Diagnostic.Error(r, "KARU401",
                $"{context} refers to page '{text}'. The application model must not reference the UI model; " +
                $"reference {string.Join(" or ", expected.Select(x => "a" + (x[0] is 'e' or 'a' ? "n " : " ") + x))} instead"));
            return null;
        }
        if (fromEntity && el.Kind is "command" or "page")
        {
            diags.Add(Diagnostic.Error(r, "KARU402",
                $"{context} refers to {el.Kind} '{text}'. Entities must not reference commands or pages; " +
                "a field can only reference another entity"));
            return null;
        }
        if (!expected.Contains(el.Kind))
        {
            diags.Add(Diagnostic.Error(r, "KARU303",
                $"{context} refers to '{text}', which is a {el.Kind}; expected {string.Join(" or ", expected.Select(x => "a" + (x[0] is 'e' or 'a' ? "n " : " ") + x))}"));
            return null;
        }
        return el;
    }

    /// <summary>Resolve "customer.name" against an entity, following ref fields. Returns the last field's body.</summary>
    YMap? ResolvePath(Element? entity, YScalar? node, string context)
    {
        if (entity == null || node == null) return null;
        var current = entity;
        var segs = node.Value.Split('.');
        for (var i = 0; i < segs.Length; i++)
        {
            var fields = M(current.Body?["fields"]);
            var children = M(current.Body?["children"]);
            var field = M(fields?[segs[i]]);
            if (field == null)
            {
                if (i == segs.Length - 1 && children?[segs[i]] != null) return new YMap { File = node.File };   // child collection
                var names = (fields?.Entries.Select(e => e.Key.Value) ?? []).ToList();
                var s = SchemaCheck.Suggest(segs[i], names);
                diags.Add(Diagnostic.Error(node, "KARU305",
                    $"{context} uses '{node.Value}', but entity '{current.Name}' has no field '{segs[i]}'." +
                    (s != null ? $" Did you mean '{s}'?" : $" Fields: {string.Join(", ", names)}")));
                return null;
            }
            if (i == segs.Length - 1) return field;
            var r = T(field["ref"]);
            if (r == null)
            {
                diags.Add(Diagnostic.Error(node, "KARU305",
                    $"{context} uses '{node.Value}', but '{segs[i]}' is not a reference, so it has no field '{segs[i + 1]}'"));
                return null;
            }
            // Resolve the ref quietly: an unresolved ref is reported where the field is declared.
            var target = QuietResolve(r.Value, current.Feature);
            if (target == null) return null;
            current = target;
        }
        return null;
    }

    Element? QuietResolve(string text, Feature from)
    {
        var dot = text.IndexOf('.');
        var f = dot > 0 ? model.FindFeature(text[..dot]) : from;
        var el = f?.Elements.GetValueOrDefault(dot > 0 ? text[(dot + 1)..] : text);
        return el?.Kind == "entity" ? el : null;
    }

    // ---------- rules ----------

    public void Run()
    {
        CollectSymbols();
        foreach (var f in model.Features)
        {
            if (f.App?.Root is YMap app) CheckApp(f, app);
            if (f.Ui?.Root is YMap ui) CheckUi(f, ui);
        }
        CheckManifestRefs();
    }

    void CheckApp(Feature f, YMap app)
    {
        foreach (var (name, body) in Entries(app["entities"]))
        {
            var entity = f.Elements.GetValueOrDefault(name.Value);
            foreach (var (fname, fbody) in Entries(M(body)?["fields"]))
            {
                var fm = M(fbody);
                var ctx = $"field '{fname.Value}' of entity '{name.Value}'";
                if (fm?["type"] != null && fm["ref"] != null)
                    diags.Add(Diagnostic.Error(fm.KeyOf("ref")!, "KARU309", $"{ctx} has both 'type' and 'ref'; give only one"));
                if (T(fm?["type"])?.Value == "enum" && fm!["values"] == null)
                    diags.Add(Diagnostic.Error(fname, "KARU309", $"{ctx} is an enum but has no 'values' list"));
                Resolve(T(fm?["ref"]), f, Layer.App, ["entity"], ctx, fromEntity: true);
                var comp = Resolve(T(fm?["computed"]), f, Layer.App, ["contract"], $"'computed' of {ctx}", fromEntity: true);
                RequireContractKind(comp, T(fm?["computed"]), "calculation", $"'computed' of {ctx}");
            }
            foreach (var (cname, child) in Entries(M(body)?["children"]))
                Resolve(T(child), f, Layer.App, ["entity"], $"child collection '{cname.Value}' of entity '{name.Value}'", fromEntity: true);
            _ = entity;
        }

        foreach (var (name, body) in Entries(app["queries"]))
        {
            var q = M(body);
            var ctx = $"query '{name.Value}'";
            var from = Resolve(T(q?["from"]), f, Layer.App, ["entity"], ctx);
            CheckCondition(q?["where"], from, $"the 'where' of {ctx}");
            foreach (var o in Scalars(q?["orderBy"])) ResolvePath(from, o, $"'orderBy' of {ctx}");
            foreach (var o in Scalars(q?["fields"])) ResolvePath(from, o, $"'fields' of {ctx}");
        }

        foreach (var (name, body) in Entries(app["events"]))
            Resolve(T(M(body)?["entity"]), f, Layer.App, ["entity"], $"event '{name.Value}'");

        var machines = Entries(app["stateMachines"]).ToList();
        foreach (var (key, body) in machines)
        {
            var parts = key.Value.Split('.');
            if (parts.Length != 2) continue;
            var ent = Resolve(new YScalar { File = key.File, Line = key.Line, Col = key.Col, Value = parts[0] }, f, Layer.App, ["entity"], $"state machine '{key.Value}'");
            var field = ent == null ? null : ResolvePath(ent, new YScalar { File = key.File, Line = key.Line, Col = key.Col, Value = parts[1] }, $"state machine '{key.Value}'");
            var values = Scalars(field?["values"]).Select(v => v.Value).ToHashSet();
            if (field == null || values.Count == 0) continue;
            foreach (var (state, next) in Entries(body))
            {
                CheckState(state, values, key.Value);
                foreach (var n in Scalars(next)) CheckState(n, values, key.Value);
            }
        }

        foreach (var (name, body) in Entries(app["commands"]))
        {
            var c = M(body);
            var ctx = $"command '{name.Value}'";
            var on = Resolve(T(c?["on"]), f, Layer.App, ["entity"], ctx);
            foreach (var r in Scalars(c?["rules"]))
                RequireContractKind(Resolve(r, f, Layer.App, ["contract"], $"'rules' of {ctx}"), r, "rule", $"'rules' of {ctx}");
            Resolve(T(c?["emits"]), f, Layer.App, ["event"], $"'emits' of {ctx}");
            CheckCondition(c?["guard"], on, $"the 'guard' of {ctx}");
            var tr = M(c?["transition"]);
            if (tr != null && on != null)
            {
                var sm = machines.FirstOrDefault(m => m.Key.Value.StartsWith(on.Name + ".", StringComparison.Ordinal));
                if (sm.Key == null)
                {
                    diags.Add(Diagnostic.Error(c!.KeyOf("transition")!, "KARU306", $"{ctx} has a transition, but entity '{on.Name}' has no state machine"));
                }
                else
                {
                    var fromS = T(tr["from"]); var toS = T(tr["to"]);
                    var allowed = Scalars(M(sm.Value)?[fromS?.Value ?? ""]).Select(x => x.Value).ToList();
                    if (fromS != null && toS != null && M(sm.Value)?[fromS.Value] is not null && !allowed.Contains(toS.Value))
                        diags.Add(Diagnostic.Error(toS, "KARU306",
                            $"{ctx} moves '{on.Name}' from {fromS.Value} to {toS.Value}, but state machine '{sm.Key.Value}' only allows {fromS.Value} -> {string.Join(", ", allowed)}"));
                    else if (fromS != null && M(sm.Value)?[fromS.Value] is null)
                        diags.Add(Diagnostic.Error(fromS, "KARU306",
                            $"{ctx} starts from state '{fromS.Value}', which state machine '{sm.Key.Value}' never leaves"));
                }
            }
        }

        foreach (var (name, body) in Entries(app["permissions"]))
        {
            Resolve(name, f, Layer.App, ["entity", "command", "query"], "permission entry");
            var roles = body is YSeq ? Scalars(body) : Entries(body).SelectMany(e => Scalars(e.Value));
            foreach (var r in roles)
                if (model.Roles.Count > 0 && !model.Roles.Contains(r.Value))
                    diags.Add(Diagnostic.Error(r, "KARU307",
                        $"role '{r.Value}' in the permissions of '{name.Value}' is not declared in app.yaml. Roles: {string.Join(", ", model.Roles)}"));
        }

        foreach (var (name, body) in Entries(app["contracts"]))
            Resolve(T(M(body)?["input"]), f, Layer.App, ["entity"], $"contract '{name.Value}'");
    }

    void CheckState(YScalar s, HashSet<string> values, string machine)
    {
        if (!values.Contains(s.Value))
            diags.Add(Diagnostic.Error(s, "KARU306",
                $"state '{s.Value}' in state machine '{machine}' is not one of the field's values: {string.Join(", ", values)}"));
    }

    void RequireContractKind(Element? c, YScalar? at, string kind, string ctx)
    {
        if (c == null || at == null) return;
        var actual = c.ContractKind;
        if (actual == null)
            diags.Add(Diagnostic.Error(at, "KARU304", $"{ctx} uses contract '{c.Name}', which has no 'kind'; add kind: {kind}"));
        else if (actual != kind)
            diags.Add(Diagnostic.Error(at, "KARU304", $"{ctx} needs a {kind} contract, but '{c.Name}' is declared with kind: {actual}"));
    }

    void CheckCondition(YNode? cond, Element? entity, string ctx)
    {
        if (cond is not YMap m || entity == null) return;
        foreach (var (k, v) in m.Entries)
        {
            switch (k.Value)
            {
                case "all" or "any": foreach (var item in S(v)?.Items ?? []) CheckCondition(item, entity, ctx); break;
                case "not": CheckCondition(v, entity, ctx); break;
                case "field": CheckFieldValue(T(v), m["value"], entity, ctx); break;
                case "op" or "value": break;
                default: CheckFieldValue(k, v, entity, ctx); break;   // shorthand { status: [Submitted] }
            }
        }
    }

    void CheckFieldValue(YScalar? field, YNode? value, Element entity, string ctx)
    {
        var f = ResolvePath(entity, field, ctx);
        var allowed = Scalars(f?["values"]).Select(x => x.Value).ToList();
        if (allowed.Count == 0) return;
        var vals = value is YSeq ? Scalars(value) : value is YScalar s ? [s] : [];
        foreach (var v in vals)
            if (!allowed.Contains(v.Value))
                diags.Add(Diagnostic.Error(v, "KARU306",
                    $"{ctx} compares '{field!.Value}' with '{v.Value}', which is not one of its values: {string.Join(", ", allowed)}"));
    }

    void CheckUi(Feature f, YMap ui)
    {
        foreach (var item in S(ui["navigation"])?.Items ?? [])
            Resolve(T(M(item)?["page"]), f, Layer.Ui, ["page"], "navigation entry");

        foreach (var (name, body) in Entries(ui["pages"]))
        {
            var p = M(body);
            var ctx = $"page '{name.Value}'";
            var tpl = T(p?["template"]);
            if (tpl != null && !ThemeTemplates.Contains(tpl.Value))
                diags.Add(Diagnostic.Error(tpl, "KARU308",
                    $"{ctx} uses template '{tpl.Value}', which the theme does not provide. Templates: {string.Join(", ", ThemeTemplates)}"));
            var grid = M(p?["grid"]);
            if (grid != null)
            {
                var q = Resolve(T(grid["query"]), f, Layer.Ui, ["query"], $"the grid of {ctx}");
                var from = q == null ? null : QuietResolve(T(q.Body?["from"])?.Value ?? "", q.Feature);
                foreach (var c in Scalars(grid["columns"])) ResolvePath(from, c, $"'columns' of {ctx}");
                foreach (var c in Scalars(grid["userFilters"])) ResolvePath(from, c, $"'userFilters' of {ctx}");
                foreach (var a in Scalars(grid["actions"])) Resolve(a, f, Layer.Ui, ["command"], $"'actions' of {ctx}");
            }
            var form = M(p?["form"]);
            if (form != null)
            {
                var ent = Resolve(T(form["entity"]), f, Layer.Ui, ["entity"], $"the form of {ctx}");
                foreach (var sec in S(form["sections"])?.Items ?? [])
                {
                    var sm = M(sec);
                    var sctx = $"section '{T(sm?["title"])?.Value}' of {ctx}";
                    foreach (var fl in Scalars(sm?["fields"])) ResolvePath(ent, fl, sctx);
                    var g = T(sm?["grid"]);
                    if (g != null && ent != null && M(ent.Body?["children"])?[g.Value] == null)
                        diags.Add(Diagnostic.Error(g, "KARU305", $"{sctx} shows grid '{g.Value}', but entity '{ent.Name}' has no child collection '{g.Value}'"));
                    CheckCondition(sm?["visibleWhen"], ent, $"'visibleWhen' of {sctx}");
                }
            }
        }
    }

    void CheckManifestRefs()
    {
        if (model.Manifest?.Root is not YMap man) return;
        var root = T(M(man["navigation"])?["root"]);
        if (root != null)
        {
            if (!root.Value.Contains('.'))
                diags.Add(Diagnostic.Error(root, "KARU301", $"navigation root '{root.Value}' must name its feature, e.g. Orders.{root.Value}"));
            else Resolve(root, null, Layer.Manifest, ["page"], "navigation root");
        }
    }
}
