using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>An entity as declared in YAML, for resolving references before the metamodel exists.</summary>
sealed class EntitySymbol(FeatureSymbols feature, YScalar key, YMap? body)
{
    public FeatureSymbols Feature { get; } = feature;
    public string Name => Key.Value;
    public YScalar Key { get; } = key;
    public YMap? Fields { get; } = body?["fields"] as YMap;
    /// <summary>The entity's declaration (null when malformed).</summary>
    public YMap? Body { get; } = body;
    public string QualifiedName => $"{Feature.Qualifier}.{Name}";
}

/// <summary>The named elements of one feature (ADR-0015: entities and queries share one name space).</summary>
sealed class FeatureSymbols(string folder, YMap? app)
{
    Dictionary<string, ValueObjectSymbol>? _valueObjects;
    Dictionary<string, ChildInfo>? _children;
    public string Folder { get; } = folder;
    public string Qualifier { get; } = Naming.PascalCase(folder);
    public YMap? App { get; } = app;
    public Dictionary<string, EntitySymbol> Entities { get; } = new();
    public Dictionary<string, YScalar> Queries { get; } = new();
    /// <summary>The value objects of the feature as declared (a duplicate key is KARU501; the first wins).</summary>
    public Dictionary<string, ValueObjectSymbol> ValueObjects => _valueObjects ??= ReadValueObjects();
    /// <summary>The child entities of the feature by entity name, with their root and collection.</summary>
    public Dictionary<string, ChildInfo> Children => _children ??= AggregateRules.Collect(Qualifier, App);
    /// <summary>The application file could not be read: unresolved names into it would only be noise.</summary>
    public bool Incomplete => App == null;

    Dictionary<string, ValueObjectSymbol> ReadValueObjects()
    {
        var all = new Dictionary<string, ValueObjectSymbol>();
        foreach (var (key, body) in (App?["valueObjects"] as YMap)?.Entries ?? [])
            all.TryAdd(key.Value, new ValueObjectSymbol(this, key, (body as YMap)?["fields"] as YMap));
        return all;
    }
}

/// <summary>A value object as declared in YAML: its key and its <c>fields</c> map (null when malformed).</summary>
sealed class ValueObjectSymbol(FeatureSymbols feature, YScalar key, YMap? fields)
{
    public FeatureSymbols Feature { get; } = feature;
    public YScalar Key { get; } = key;
    public YMap? Fields { get; } = fields;
    public string Name => Key.Value;
    public string QualifiedName => $"{Feature.Qualifier}.{Name}";
}

sealed class SymbolTable
{
    public List<FeatureSymbols> Features { get; } = new();
    public FeatureSymbols? Find(string qualifier) => Features.FirstOrDefault(f => f.Qualifier == qualifier);
}

/// <summary>Builds the per-feature symbol table, checks names across element kinds and resolves every field
/// <c>ref</c>; queries are checked by <see cref="QueryRules"/> against the same table.</summary>
static class ReferenceRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = Collect(model, diags);
        foreach (var f in table.Features)
            foreach (var entity in f.Entities.Values)
                foreach (var (fieldKey, fieldNode) in entity.Fields?.Entries ?? [])
                {
                    if (fieldNode is not YMap field) continue;
                    if (field["ref"] is YScalar r)
                    {
                        var target = Resolve(table, f, r, $"field '{fieldKey.Value}' of entity '{entity.Name}'", diags);
                        if (target != null && !AggregateRules.Misuse(target, r, r.Value, diags))
                            KeyRules.Refuse(target, r, r.Value, "and cannot be referenced", diags);
                    }
                    else if (field["value"] is YScalar v && field["type"] == null)
                        ValueObjectRules.Resolve(table, f, v, diags);
                }
        AggregateRules.Check(table, diags);
        QueryRules.Check(table, diags);
    }

    static SymbolTable Collect(LoadedModel model, List<Diagnostic> diags)
    {
        var table = new SymbolTable();
        foreach (var lf in model.Features)
        {
            var app = lf.App?.Root as YMap;
            var f = new FeatureSymbols(lf.Folder, app);
            table.Features.Add(f);
            if (app == null) continue;
            foreach (var (key, body) in (app["entities"] as YMap)?.Entries ?? [])
                f.Entities.TryAdd(key.Value, new EntitySymbol(f, key, body as YMap));   // a duplicate key is KARU501
            foreach (var (key, _) in (app["queries"] as YMap)?.Entries ?? [])
            {
                if (f.Entities.ContainsKey(key.Value))
                {
                    diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
                        $"'{key.Value}' is already an entity in this feature; entities and queries of a feature need unique names, so rename the query"));
                    continue;
                }
                f.Queries.TryAdd(key.Value, key);
            }
        }
        return table;
    }

    /// <summary>Resolves <c>Entity</c> (same feature) or <c>Feature.Entity</c>. Reports at <paramref name="r"/> when
    /// <paramref name="diags"/> is given; returns null when the name does not resolve to an entity.</summary>
    public static EntitySymbol? Resolve(SymbolTable table, FeatureSymbols from, YScalar r, string context, List<Diagnostic>? diags)
    {
        var text = r.Value;
        var dot = text.IndexOf('.');
        var target = from;
        var name = text;
        if (dot >= 0)
        {
            var qualifier = text[..dot];
            name = text[(dot + 1)..];
            var found = table.Find(qualifier);
            if (found == null)
            {
                var s = Suggest(qualifier, table.Features.Select(x => x.Qualifier));
                diags?.Add(Diagnostic.Error(r, Codes.ReferenceUnresolved,
                    $"{context} refers to '{text}', but there is no feature '{qualifier}'" +
                    (s != null ? $"; did you mean '{s}.{name}'?" : $". Features: {string.Join(", ", table.Features.Select(x => x.Qualifier))}")));
                return null;
            }
            target = found;
        }
        if (target.Entities.TryGetValue(name, out var entity)) return entity;
        if (target.Incomplete) return null;
        if (target.Queries.ContainsKey(name))
        {
            diags?.Add(Diagnostic.Error(r, Codes.ReferenceNotEntity,
                $"{context} refers to '{text}', but a reference must name an entity, and '{name}' is a query"));
            return null;
        }
        var elsewhere = dot < 0
            ? table.Features.Where(x => x != target).Select(x => x.Entities.GetValueOrDefault(name)).FirstOrDefault(x => x != null)
            : null;
        string hint;
        if (elsewhere != null)
            hint = $"; '{name}' is an entity of feature '{elsewhere.Feature.Qualifier}', so write '{elsewhere.QualifiedName}'";
        else
        {
            var s = Suggest(name, target.Entities.Keys);
            hint = s != null ? $"; did you mean '{(dot >= 0 ? target.Qualifier + "." : "")}{s}'?"
                : target.Entities.Count > 0 ? $". Entities: {string.Join(", ", target.Entities.Keys)}" : "";
        }
        diags?.Add(Diagnostic.Error(r, Codes.ReferenceUnresolved,
            $"{context} refers to '{text}', but no entity '{name}' exists in feature '{target.Qualifier}'{hint}"));
        return null;
    }

    /// <summary>The closest candidate within edit distance 2 (ignoring case), or null.</summary>
    public static string? Suggest(string input, IEnumerable<string> candidates)
    {
        string? best = null;
        var bestD = int.MaxValue;
        foreach (var c in candidates)
        {
            var d = Distance(input.ToLowerInvariant(), c.ToLowerInvariant());
            if (d < bestD) { bestD = d; best = c; }
        }
        return bestD <= 2 && bestD < input.Length && best != input ? best : null;
    }

    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
