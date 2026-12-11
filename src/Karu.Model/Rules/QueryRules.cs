using System.Globalization;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>The field a path ends in: its type, for enums its values, and whether the field is required (filled by
/// <see cref="QueryRules.ResolvePath"/>; the view rules read it to know whether <c>isNull</c> is offered).</summary>
readonly record struct Terminal(FieldType Type, IReadOnlyList<string> Values, bool Required = false, string? Target = null,
    KeyType KeyType = KeyType.Int);

/// <summary>A declared query parameter as the conditions see it: the name, its type (<c>null</c> for <c>ref</c> or for a
/// declaration that is itself invalid), the qualified entity a <c>ref</c> parameter takes, whether it is required and the
/// key it is declared at (<c>null</c> when built from the metamodel). <see cref="Used"/> is set when a condition names it.
/// An invalid declaration (<see cref="Valid"/> false) is reported where it is declared; conditions that name it stay silent.</summary>
sealed record ParamSymbol(string Name, FieldType? Type, string? RefTarget, bool Required, YScalar? Node, bool Valid = true)
{
    public bool Used { get; set; }
}

/// <summary>Checks named queries: the <c>from</c> entity, every path in <c>select</c>, <c>where</c> and
/// <c>orderBy</c>, and condition values against the path's terminal field. <see cref="ReadCondition"/> is shared with
/// the metamodel builder, which turns the same YAML into typed <see cref="ConditionDef"/> values.</summary>
static class QueryRules
{
    static readonly Dictionary<string, CondOp> Ops = new()
    {
        ["eq"] = CondOp.Eq, ["ne"] = CondOp.Ne, ["lt"] = CondOp.Lt, ["le"] = CondOp.Le, ["gt"] = CondOp.Gt,
        ["ge"] = CondOp.Ge, ["in"] = CondOp.In, ["contains"] = CondOp.Contains, ["startsWith"] = CondOp.StartsWith,
        ["isNull"] = CondOp.IsNull,
    };

    public static void Check(SymbolTable table, List<Diagnostic> diags)
    {
        foreach (var f in table.Features)
            foreach (var (key, node) in (f.App?["queries"] as YMap)?.Entries ?? [])
            {
                if (node is not YMap q) continue;
                var ctx = $"query '{key.Value}'";
                var symbols = ReadParams(table, f, q["params"] as YMap, ctx, diags);
                if (q.KeyOf("sql") != null) continue;   // a sql query: its parameters are used in the .sql files (group 4)
                if (q["from"] is not YScalar fromNode) continue;
                var from = ReferenceRules.Resolve(table, f, fromNode, ctx, diags);
                if (from == null || AggregateRules.Misuse(from, fromNode, fromNode.Value, diags)
                    || KeyRules.Refuse(from, fromNode, fromNode.Value, "and cannot be the from of a query", diags)) continue;
                Terminal? Resolve(YScalar p) => ResolvePath(table, from, p, ctx, diags);
                foreach (var item in (q["select"] as YSeq)?.Items ?? [])
                    if (item is YScalar s) Resolve(s);
                foreach (var item in (q["orderBy"] as YSeq)?.Items ?? [])
                    if (OrderPath(item) is { } s) Resolve(s);
                var before = diags.Count;
                if (q["where"] is { } where) ReadCondition(where, Resolve, ctx, diags, param: symbols);
                // A where with errors may have lost its uses (a misspelt name, an unreadable item): no unused report then.
                if (diags.Count != before) continue;
                foreach (var p in symbols.Values)
                    if (p is { Used: false, Valid: true, Node: { } at })
                        diags.Add(Diagnostic.Error(at, Codes.QueryParam,
                            $"{ctx} declares the parameter '{p.Name}' but does not use it; use it in where as {{ param: {p.Name} }} or remove it"));
            }
    }

    static readonly Dictionary<string, FieldType> ParamTypes = new()
    {
        ["string"] = FieldType.String, ["int"] = FieldType.Int, ["decimal"] = FieldType.Decimal, ["bool"] = FieldType.Bool,
        ["date"] = FieldType.Date, ["datetime"] = FieldType.DateTime,
    };

    /// <summary>Reads the <c>params</c> of one query (YAML or sql) into a table by name: both or neither of <c>type</c> and
    /// <c>ref</c>, and an unresolved or child-entity <c>ref</c>, are KARU325 / KARU318 here.</summary>
    static Dictionary<string, ParamSymbol> ReadParams(SymbolTable table, FeatureSymbols f, YMap? @params, string ctx, List<Diagnostic> diags)
    {
        var symbols = new Dictionary<string, ParamSymbol>(StringComparer.Ordinal);
        foreach (var (key, node) in @params?.Entries ?? [])
        {
            if (node is not YMap body) continue;   // reported by the schema check
            var required = IsTrue(body["required"]);
            var type = body["type"] as YScalar;
            var reference = body["ref"] as YScalar;
            ParamSymbol symbol;
            if ((type == null) == (reference == null))
            {
                diags.Add(Diagnostic.Error(key, Codes.QueryParam, type != null
                    ? $"{ctx} declares parameter '{key.Value}' with both type and ref; a parameter declares either type or ref"
                    : $"{ctx} declares parameter '{key.Value}' with neither type nor ref; a parameter declares either type or ref"));
                symbol = new ParamSymbol(key.Value, null, null, required, key, Valid: false);
            }
            else if (type != null)
                symbol = ParamTypes.TryGetValue(type.Value, out var t)
                    ? new ParamSymbol(key.Value, t, null, required, key)
                    : new ParamSymbol(key.Value, null, null, required, key, Valid: false);   // reported by the schema check
            else
            {
                // An unresolved ref is a parameter error (KARU325) with the reference rules' wording and did-you-mean.
                var unresolved = new List<Diagnostic>();
                var target = ReferenceRules.Resolve(table, f, reference!, $"{ctx} parameter '{key.Value}'", unresolved);
                diags.AddRange(unresolved.Select(d => d with { Code = Codes.QueryParam }));
                symbol = target == null || AggregateRules.Misuse(target, reference!, reference!.Value, diags)
                    ? new ParamSymbol(key.Value, null, null, required, key, Valid: false)
                    : new ParamSymbol(key.Value, null, target.QualifiedName, required, key);
            }
            symbols.TryAdd(key.Value, symbol);
        }
        return symbols;
    }

    /// <summary>The path node of an orderBy item: a path string or { field: path, dir: asc|desc }.</summary>
    public static YScalar? OrderPath(YNode item) => item switch
    {
        YScalar s => s,
        YMap m => m["field"] as YScalar,
        _ => null,
    };

    /// <summary>Resolves a field path (<c>brand.name</c>, <c>id</c>) from <paramref name="entity"/> through reference
    /// fields to its last field, reporting at <paramref name="node"/>. Shared by the query rules and the UI rules
    /// (user filters). <paramref name="code"/> overrides the codes of the errors (default KARU320 for an unknown
    /// field and KARU321 for a path through a field that is not a reference). A path that ends on a computed field that
    /// is not stored is KARU907 whatever <paramref name="code"/> says.</summary>
    /// <summary>The default tail of the KARU323 message for a <c>{ param }</c> value.</summary>
    public const string QueryParamText = "conditions here take no parameters";

    public static Terminal? ResolvePath(SymbolTable table, EntitySymbol entity, YScalar node, string ctx, List<Diagnostic> diags,
        string? code = null)
    {
        var segs = node.Value.Split('.');
        var current = entity;
        for (var i = 0; i < segs.Length; i++)
        {
            var seg = segs[i];
            var last = i == segs.Length - 1;
            var fields = current.Fields;
            if (seg == "id" && fields?.KeyOf("id") == null)
            {
                if (last) return new Terminal(FieldType.Id, [], KeyType: KeyDeclaration.Read(current.Body)?.Type ?? KeyType.Int);
                diags.Add(Diagnostic.Error(node, code ?? Codes.PathNotReference,
                    $"{ctx} uses '{node.Value}', but 'id' is not a reference, so it has no field '{segs[i + 1]}'"));
                return null;
            }
            if (fields?.KeyOf(seg) == null)
            {
                var names = fields?.Entries.Select(e => e.Key.Value).ToList() ?? [];
                var s = ReferenceRules.Suggest(seg, names);
                diags.Add(Diagnostic.Error(node, code ?? Codes.QueryPathUnresolved,
                    $"{ctx} uses '{node.Value}', but entity '{current.Name}' has no field '{seg}'" +
                    (s != null ? $"; did you mean '{s}'?" : $". Fields: {string.Join(", ", ["id", .. names])}")));
                return null;
            }
            if (fields[seg] is not YMap body) return null;   // reported by the schema check
            var r = body["ref"] as YScalar;
            if (body.KeyOf("type") == null && r == null && body.KeyOf("value") != null)
            {
                // The value object itself is reported where the field is declared (KARU315).
                if (ValueObjectRules.OfField(table, current.Feature, body) is not { } vo) return null;
                // A value field is selected by exactly one of its parts.
                var parts = vo.Fields?.Entries ?? [];
                if (last)
                {
                    var first = parts.Count > 0 ? parts[0].Key.Value : "<part>";
                    diags.Add(Diagnostic.Error(node, Codes.ValueFieldMisuse,
                        $"{ctx} uses '{node.Value}', but a value field is selected by its parts, such as '{seg}.{first}'"));
                    return null;
                }
                var partName = segs[i + 1];
                if (parts.FirstOrDefault(e => e.Key.Value == partName) is not { Key: not null } part)
                {
                    var names = parts.Select(e => e.Key.Value).ToList();
                    var sug = ReferenceRules.Suggest(partName, names);
                    diags.Add(Diagnostic.Error(node, code ?? Codes.QueryPathUnresolved,
                        $"{ctx} uses '{node.Value}', but value object '{vo.Name}' has no field '{partName}'" +
                        (sug != null ? $"; did you mean '{sug}'?" : $". Fields: {string.Join(", ", names)}")));
                    return null;
                }
                if (i + 2 < segs.Length)
                {
                    diags.Add(Diagnostic.Error(node, code ?? Codes.PathNotReference,
                        $"{ctx} uses '{node.Value}', but '{partName}' is not a reference, so it has no field '{segs[i + 2]}'"));
                    return null;
                }
                if (part.Value is not YMap partBody || partBody["type"] is not YScalar pt || FieldRules.TypeOf(pt.Value) is not { } ptype) return null;
                var partValues = (partBody["values"] as YSeq)?.Items.OfType<YScalar>().Select(v => v.Value).ToArray() ?? [];
                return new Terminal(ptype, partValues, IsTrue(body["required"]) && IsTrue(partBody["required"]));
            }
            if (last)
            {
                if (body.KeyOf("computed") != null && !IsTrue(body["stored"]))
                {
                    diags.Add(Diagnostic.Error(node, Codes.NotStoredInQuery,
                        $"'{node.Value}' is calculated on read and has no column; only stored fields can be used in queries, conditions, user filters and views"));
                    return null;
                }
                var required = IsTrue(body["required"]);
                if (r != null) return new Terminal(FieldType.Ref, [], required, ReferenceRules.Resolve(table, current.Feature, r, "", null)?.QualifiedName);
                if (body["type"] is not YScalar t || FieldRules.TypeOf(t.Value) is not { } type) return null;
                var values = (body["values"] as YSeq)?.Items.OfType<YScalar>().Select(v => v.Value).ToArray() ?? [];
                return new Terminal(type, values, required);
            }
            if (r == null)
            {
                diags.Add(Diagnostic.Error(node, code ?? Codes.PathNotReference,
                    $"{ctx} uses '{node.Value}', but '{seg}' is not a reference, so it has no field '{segs[i + 1]}'"));
                return null;
            }
            // An unresolved ref is reported where the field is declared.
            var target = ReferenceRules.Resolve(table, current.Feature, r, "", null);
            if (target == null) return null;
            current = target;
        }
        return null;
    }

    internal static bool IsTrue(YNode? n) => n is YScalar st
        && YamlTreeLoader.ScalarToJson(st) is { Type: Newtonsoft.Json.Linq.JTokenType.Boolean } j && (bool)j;

    /// <summary>Reads an ADR-0002 condition. Errors go to <paramref name="diags"/>; with null diagnostics (the
    /// builder, after validation) any error is a bug and throws. Returns null when any part is invalid.
    /// <paramref name="paramText"/> ends the KARU323 message for a <c>{ param }</c> value (default
    /// <see cref="QueryParamText"/>; the view rules say views take no parameters). With <paramref name="param"/> (the
    /// declared parameters of a named query by name) a <c>{ param: name }</c> value is checked (KARU325) and read as a
    /// <see cref="ParamRef"/>, and the symbol is marked used; without it the value is KARU323.</summary>
    public static ConditionDef? ReadCondition(YNode node, Func<YScalar, Terminal?> resolve, string ctx, List<Diagnostic>? diags,
        string paramText = QueryParamText, IReadOnlyDictionary<string, ParamSymbol>? param = null)
    {
        if (node is not YMap m) return null;
        if (m["all"] is YSeq all) return Items(all, resolve, ctx, diags, paramText, param) is { } a ? new CondAll(a) : null;
        if (m["any"] is YSeq any) return Items(any, resolve, ctx, diags, paramText, param) is { } b ? new CondAny(b) : null;
        if (m.KeyOf("not") != null) return m["not"] is { } inner && ReadCondition(inner, resolve, ctx, diags, paramText, param) is { } c ? new CondNot(c) : null;
        if (m.KeyOf("field") != null)
        {
            if (m["field"] is not YScalar path || m["op"] is not YScalar opNode || !Ops.TryGetValue(opNode.Value, out var op)) return null;
            return Compare(path, op, opNode, m["value"], resolve, ctx, diags, paramText, param);
        }
        // Shorthand { path: value | [values] }; several keys must all hold.
        var parts = new List<ConditionDef>();
        var ok = m.Entries.Count > 0;
        foreach (var (key, value) in m.Entries)
        {
            var cond = Compare(key, value is YSeq ? CondOp.In : CondOp.Eq, null, value, resolve, ctx, diags, paramText, param);
            if (cond == null) ok = false;
            else parts.Add(cond);
        }
        if (!ok) return null;
        return parts.Count == 1 ? parts[0] : new CondAll(parts);
    }

    static List<ConditionDef>? Items(YSeq seq, Func<YScalar, Terminal?> resolve, string ctx, List<Diagnostic>? diags, string paramText,
        IReadOnlyDictionary<string, ParamSymbol>? param)
    {
        var items = seq.Items.Select(i => ReadCondition(i, resolve, ctx, diags, paramText, param)).ToList();
        return items.Count > 0 && items.All(i => i != null) ? items.Cast<ConditionDef>().ToList() : null;
    }

    static CondCompare? Compare(YScalar pathNode, CondOp op, YScalar? opNode, YNode? value, Func<YScalar, Terminal?> resolve,
        string ctx, List<Diagnostic>? diags, string paramText, IReadOnlyDictionary<string, ParamSymbol>? param)
    {
        var path = pathNode.Value;
        var ok = true;
        if (param != null && Params(value).Any()) return CompareParam(pathNode, op, opNode, value, resolve, ctx, diags, param);
        foreach (var p in Params(value))
        {
            Report(diags, p.Key, Codes.QueryParamNotSupported,
                $"{ctx} uses {{ param: {(p.Value as YScalar)?.Value} }} for '{path}', but {paramText}");
            ok = false;
        }
        var resolved = resolve(pathNode);
        if (resolved is not { } t || !ok) return null;
        var opText = opNode?.Value ?? (op == CondOp.In ? "in" : "eq");
        var at = (YNode?)opNode ?? pathNode;

        if (t.Type == FieldType.Ref && op != CondOp.IsNull)
        {
            Report(diags, pathNode, Codes.ConditionValue,
                $"{ctx} compares '{path}', which is a reference; a condition on a reference field can only use op: isNull. " +
                $"Compare a field of the referenced entity instead, e.g. '{path}.name'");
            return null;
        }
        if (op == CondOp.IsNull) return new CondCompare(path, op, null);
        if (OperatorMisfit(t, op, opText, path, at, ctx, diags)) return null;
        if (op == CondOp.In)
        {
            if (value is not YSeq seq) return null;   // reported by the schema check
            var list = new List<object>();
            foreach (var item in seq.Items)
                if (item is YScalar s && Convert(t, s, path, ctx, diags) is { } v) list.Add(v);
                else ok = false;
            return ok && list.Count > 0 ? new CondCompare(path, op, list) : null;
        }
        if (value is not YScalar scalar) return null;   // reported by the schema check
        return Convert(t, scalar, path, ctx, diags) is { } typed ? new CondCompare(path, op, typed) : null;
    }

    static CondCompare? CompareParam(YScalar pathNode, CondOp op, YScalar? opNode, YNode? value, Func<YScalar, Terminal?> resolve,
        string ctx, List<Diagnostic>? diags, IReadOnlyDictionary<string, ParamSymbol> declared)
    {
        var path = pathNode.Value;
        var first = Params(value).First();
        if (first.Value is not YScalar nameNode) return null;   // reported by the schema check
        if (!declared.TryGetValue(nameNode.Value, out var p))
        {
            var s = ReferenceRules.Suggest(nameNode.Value, declared.Keys);
            Report(diags, nameNode, Codes.QueryParam,
                $"{ctx} declares no parameter '{nameNode.Value}'" +
                (s != null ? $"; did you mean '{s}'?" : declared.Count > 0 ? $". Parameters: {string.Join(", ", declared.Keys)}" : "; declare it under params"));
            return null;
        }
        p.Used = true;
        if (op == CondOp.In)
        {
            Report(diags, first.Key, Codes.QueryParam,
                $"{ctx} compares '{path}' with {{ param: {nameNode.Value} }} as the list of 'in', but a parameter holds one value, so it cannot be the list of 'in'; use eq");
            return null;
        }
        var resolved = resolve(pathNode);
        if (resolved is not { } t || !p.Valid) return null;
        var opText = opNode?.Value ?? "eq";
        var at = (YNode?)opNode ?? pathNode;
        if (op == CondOp.IsNull)
        {
            Report(diags, nameNode, Codes.QueryParam, $"{ctx}: 'isNull' takes no value, so '{path}' cannot be compared with the parameter '{p.Name}'");
            return null;
        }
        if (t.Type == FieldType.Enum)
        {
            Report(diags, nameNode, Codes.QueryParam,
                $"{ctx} compares the enum field '{path}' with the parameter '{p.Name}', but enum fields take no parameter yet; use a view or a user filter");
            return null;
        }
        if (p.RefTarget != null)
        {
            if (t.Type != FieldType.Ref)
            {
                Report(diags, nameNode, Codes.QueryParam,
                    $"{ctx} compares '{path}' with the parameter '{p.Name}', but '{path}' is of type {TypeName(t.Type)} and the parameter '{p.Name}' refers to {p.RefTarget}");
                return null;
            }
            if (t.Target != p.RefTarget)
            {
                Report(diags, nameNode, Codes.QueryParam,
                    $"{ctx} compares '{path}' with the parameter '{p.Name}', but '{path}' refers to {t.Target} and the parameter '{p.Name}' to {p.RefTarget}");
                return null;
            }
            if (op is not (CondOp.Eq or CondOp.Ne))
            {
                Report(diags, at, Codes.QueryParam,
                    $"{ctx}: '{opText}' does not apply to the reference parameter '{p.Name}'; a reference compares with eq or ne");
                return null;
            }
            return new CondCompare(path, op, new ParamRef(p.Name));
        }
        var fits = p.Type is { } pt && t.Type == pt || p is { Type: FieldType.Int } && t.Type == FieldType.Id && t.KeyType == KeyType.Int;
        if (!fits)
        {
            var shown = t.Type == FieldType.Ref ? $"refers to {t.Target}" : $"is of type {TypeName(t.Type)}";
            Report(diags, nameNode, Codes.QueryParam,
                $"{ctx} compares '{path}' with the parameter '{p.Name}', but '{path}' {shown} and the parameter '{p.Name}' is of type {TypeName(p.Type!.Value)}");
            return null;
        }
        if (OperatorMisfit(t, op, opText, path, at, ctx, diags)) return null;
        return new CondCompare(path, op, new ParamRef(p.Name));
    }

    static bool OperatorMisfit(Terminal t, CondOp op, string opText, string path, YNode at, string ctx, List<Diagnostic>? diags)
    {
        if (op is CondOp.Contains or CondOp.StartsWith && t.Type != FieldType.String)
        {
            Report(diags, at, Codes.ConditionValue, $"{ctx}: '{opText}' applies to text fields only, but '{path}' is of type {TypeName(t.Type)}");
            return true;
        }
        if (op is CondOp.Lt or CondOp.Le or CondOp.Gt or CondOp.Ge && t.Type is FieldType.Bool or FieldType.Enum)
        {
            Report(diags, at, Codes.ConditionValue, $"{ctx}: '{opText}' does not apply to {TypeName(t.Type)} fields such as '{path}'; use eq, ne or in");
            return true;
        }
        return false;
    }

    static IEnumerable<KeyValuePair<YScalar, YNode>> Params(YNode? value) =>
        value switch
        {
            YMap m => m.Entries.Where(e => e.Key.Value == "param"),
            YSeq s => s.Items.SelectMany(Params),
            _ => [],
        };

    static object? Convert(Terminal t, YScalar v, string path, string ctx, List<Diagnostic>? diags)
    {
        var j = YamlTreeLoader.ScalarToJson(v);
        var isText = j.Type == Newtonsoft.Json.Linq.JTokenType.String;
        var inv = CultureInfo.InvariantCulture;
        switch (t.Type)
        {
            case FieldType.String when isText: return v.Value;
            case FieldType.Enum when isText && t.Values.Contains(v.Value): return v.Value;
            case FieldType.Id when t.KeyType != KeyType.Int:
                // A uuid or string id takes its canonical text (RecordKey), put in quotes in YAML.
                if (isText && RecordKey.TryParse(v.Value, t.KeyType == KeyType.Uuid ? RecordKeyPartType.Uuid : RecordKeyPartType.String, out _))
                    return v.Value;
                break;
            case FieldType.Int or FieldType.Id when j.Type == Newtonsoft.Json.Linq.JTokenType.Integer: return (long)j;
            case FieldType.Decimal when j.Type is Newtonsoft.Json.Linq.JTokenType.Integer or Newtonsoft.Json.Linq.JTokenType.Float
                && decimal.TryParse(v.Value, NumberStyles.Float, inv, out var d): return d;
            case FieldType.Bool when j.Type == Newtonsoft.Json.Linq.JTokenType.Boolean: return (bool)j;
            case FieldType.Date when isText && DateOnly.TryParseExact(v.Value, "yyyy-MM-dd", inv, DateTimeStyles.None, out var date): return date;
            case FieldType.DateTime when isText && DateTimeOffset.TryParse(v.Value, inv, DateTimeStyles.AssumeUniversal, out var dto): return dto.UtcDateTime;
        }
        var shown = j.Type == Newtonsoft.Json.Linq.JTokenType.Null ? "empty (use op: isNull for 'no value')" : $"'{v.Value}'";
        string msg;
        if (t.Type == FieldType.Enum)
        {
            var s = ReferenceRules.Suggest(v.Value, t.Values);
            msg = $"{ctx} compares '{path}' with {shown}, which is not one of its values: {string.Join(", ", t.Values)}" +
                  (s != null ? $"; did you mean '{s}'?" : "");
        }
        else
            msg = $"{ctx} compares '{path}' with {shown}, but '{path}' is of type {TypeName(t.Type)} and needs {Expected(t)}";
        Report(diags, v, Codes.ConditionValue, msg);
        return null;
    }

    static string TypeName(FieldType t) => t switch
    {
        FieldType.Ref => "reference",
        _ => t.ToString().ToLowerInvariant(),
    };

    static string Expected(Terminal terminal) => terminal.Type switch
    {
        FieldType.Id when terminal.KeyType == KeyType.Uuid => "a uuid in lowercase, such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301 (in quotes)",
        FieldType.Id when terminal.KeyType == KeyType.String => "text (put numbers in quotes)",
        FieldType.String => "text (put numbers and true/false in quotes)",
        FieldType.Int or FieldType.Id => "a whole number",
        FieldType.Decimal => "a number",
        FieldType.Bool => "true or false",
        FieldType.Date => "a date such as 2026-01-31",
        FieldType.DateTime => "a date and time such as 2026-01-31T09:30:00Z",
        _ => "a value",
    };

    static void Report(List<Diagnostic>? diags, YNode at, string code, string msg)
    {
        if (diags == null) throw new InvalidOperationException($"Unvalidated query condition: {msg}");
        diags.Add(Diagnostic.Error(at, code, msg));
    }
}
