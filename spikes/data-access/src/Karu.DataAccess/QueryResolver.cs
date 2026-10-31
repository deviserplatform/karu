namespace Karu.DataAccess;

// ---------- Resolved (validated) query: the platform-owned, dialect-free input to every IQueryCompiler ----------
// Every identifier in here came from the metamodel; every value is already converted to its storage form.

public sealed record ResolvedField(string Path, string TableAlias, string Column, FieldDef Field, string OutputName);
public sealed record ResolvedJoin(string Alias, string Table, string ParentAlias, string ForeignKeyColumn, string TargetIdColumn);

public abstract record RCondition;
public sealed record RCompare(ResolvedField Field, Op Op, object? Value) : RCondition;
public sealed record RAll(IReadOnlyList<RCondition> Items) : RCondition;
public sealed record RAny(IReadOnlyList<RCondition> Items) : RCondition;
public sealed record RNot(RCondition Inner) : RCondition;

public sealed record ResolvedSort(ResolvedField Field, bool Descending);

public sealed record ResolvedQuery(
    string Table,
    string RootAlias,
    IReadOnlyList<ResolvedField> Select,
    IReadOnlyList<ResolvedJoin> Joins,
    RCondition? Where,
    IReadOnlyList<ResolvedSort> OrderBy,
    int? Limit,
    int? Offset);

/// <summary>
/// Validates a query against the metamodel and produces a ResolvedQuery. Unknown entities, fields,
/// operators, parameters or non-allow-listed user filters are rejected here, before any SQL exists.
/// </summary>
public sealed class QueryResolver
{
    public const int MaxPageSize = 500;
    public const int MaxInListSize = 500;
    public const string EscapeChar = "\\";

    private readonly Metamodel _model;

    public QueryResolver(Metamodel model) => _model = model;

    /// <param name="rowFilter">Trusted condition from the row-level filter hook; may use any field of the entity.</param>
    public ResolvedQuery Resolve(QueryRequest request, Condition? rowFilter = null)
    {
        var def = request.Definition;
        var scope = new Scope(_model, _model.Get(def.From));

        if (def.Fields.Count == 0) throw new QueryValidationException($"Query '{def.Name}' selects no fields");
        var select = def.Fields.Select(scope.Field).ToList();

        var parts = new List<RCondition>();
        if (def.Where is not null) parts.Add(ResolveCondition(def.Where, scope, request, allowList: null));

        if (request.UserFilters is { Count: > 0 } uf)
        {
            var allow = def.UserFilters ?? [];
            foreach (var f in uf) parts.Add(ResolveCondition(f, scope, request, allow));
        }

        if (rowFilter is not null) parts.Add(ResolveCondition(rowFilter, scope, request, allowList: null));

        var sortSpecs = request.Sort ?? def.OrderBy ?? [];
        var sort = new List<ResolvedSort>();
        foreach (var s in sortSpecs)
        {
            // User sort is restricted to fields the query already exposes.
            if (request.Sort is not null && !def.Fields.Contains(s.Field, StringComparer.Ordinal))
                throw new QueryValidationException($"Sorting by '{s.Field}' is not allowed");
            sort.Add(new ResolvedSort(scope.Field(s.Field), s.Descending));
        }
        // Stable paging: always end with the root id.
        if (!sort.Any(s => s.Field.Path == "id")) sort.Add(new ResolvedSort(scope.Field("id"), false));

        int? limit = null, offset = null;
        if (request.PageSize is { } size)
        {
            if (size is < 1 or > MaxPageSize) throw new QueryValidationException($"Page size must be 1..{MaxPageSize}");
            var page = request.Page ?? 1;
            if (page < 1) throw new QueryValidationException("Page must be >= 1");
            limit = size;
            offset = (page - 1) * size;
        }

        RCondition? where = parts.Count switch { 0 => null, 1 => parts[0], _ => new RAll(parts) };
        return new ResolvedQuery(scope.Root.Table, Scope.RootAlias, select, scope.Joins, where, sort, limit, offset);
    }

    private RCondition ResolveCondition(Condition c, Scope scope, QueryRequest req, IReadOnlyList<string>? allowList) => c switch
    {
        All a when a.Items.Count > 0 => new RAll(a.Items.Select(i => ResolveCondition(i, scope, req, allowList)).ToList()),
        Any a when a.Items.Count > 0 => new RAny(a.Items.Select(i => ResolveCondition(i, scope, req, allowList)).ToList()),
        All or Any => throw new QueryValidationException("all/any needs at least one condition"),
        Not n => new RNot(ResolveCondition(n.Inner, scope, req, allowList)),
        Compare cmp => ResolveCompare(cmp, scope, req, allowList),
        _ => throw new QueryValidationException($"Unknown condition {c.GetType().Name}"),
    };

    private RCompare ResolveCompare(Compare c, Scope scope, QueryRequest req, IReadOnlyList<string>? allowList)
    {
        if (allowList is not null && !allowList.Contains(c.Field, StringComparer.Ordinal))
            throw new QueryValidationException($"Filtering on '{c.Field}' is not allowed for query '{req.Definition.Name}'");
        if (!Operators.ByName.TryGetValue(c.Op, out var op))
            throw new QueryValidationException($"Unknown operator '{c.Op}'");

        var field = scope.Field(c.Field);
        var fd = field.Field;
        var raw = c.Value is ParamRef p ? Param(p, req) : c.Value;

        object? value;
        switch (op)
        {
            case Op.IsNull:
                value = raw switch { null => true, bool b => b, "true" => true, "false" => false,
                    _ => throw new QueryValidationException("isNull takes true or false") };
                break;
            case Op.In:
                if (raw is not System.Collections.IEnumerable list || raw is string)
                    throw new QueryValidationException($"'in' on '{c.Field}' needs a list");
                var items = list.Cast<object?>().Select(v => SqliteValueConverter.ToDb(fd, v)).ToList();
                if (items.Count is 0 or > MaxInListSize) throw new QueryValidationException($"'in' list size must be 1..{MaxInListSize}");
                value = items;
                break;
            case Op.Contains or Op.StartsWith:
                if (fd.Type != FieldType.String)
                    throw new QueryValidationException($"'{c.Op}' only applies to string fields; '{c.Field}' is {fd.Type}");
                var s = (string)SqliteValueConverter.ToDb(fd, raw);
                var escaped = EscapeLike(s);
                value = op == Op.Contains ? $"%{escaped}%" : $"{escaped}%";
                break;
            case Op.Lt or Op.Le or Op.Gt or Op.Ge when fd.Type is FieldType.Bool or FieldType.Enum:
                throw new QueryValidationException($"'{c.Op}' does not apply to {fd.Type} field '{c.Field}'");
            default:
                value = SqliteValueConverter.ToDb(fd, raw);
                break;
        }
        return new RCompare(field, op, value);
    }

    /// <summary>LIKE wildcards in user input are data, not patterns.</summary>
    public static string EscapeLike(string s) =>
        s.Replace(EscapeChar, EscapeChar + EscapeChar).Replace("%", EscapeChar + "%").Replace("_", EscapeChar + "_");

    private static object? Param(ParamRef p, QueryRequest req)
    {
        var declared = req.Definition.Parameters ?? new Dictionary<string, FieldType>();
        if (!declared.ContainsKey(p.Name)) throw new QueryValidationException($"Undeclared parameter '{p.Name}'");
        if (req.Parameters is null || !req.Parameters.TryGetValue(p.Name, out var v))
            throw new QueryValidationException($"Missing value for parameter '{p.Name}'");
        return v;
    }

    /// <summary>Resolves field paths (including reference chains) and collects the joins they need.</summary>
    private sealed class Scope
    {
        public const string RootAlias = "t0";
        private readonly Metamodel _model;
        private readonly List<ResolvedJoin> _joins = [];
        private readonly Dictionary<string, (string Alias, EntityDef Entity)> _byPath = new(StringComparer.Ordinal);
        public EntityDef Root { get; }
        public IReadOnlyList<ResolvedJoin> Joins => _joins;

        public Scope(Metamodel model, EntityDef root) { _model = model; Root = root; }

        public ResolvedField Field(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new QueryValidationException("Empty field path");
            var segments = path.Split('.');
            var alias = RootAlias;
            var entity = Root;
            var prefix = "";
            for (var i = 0; i < segments.Length; i++)
            {
                if (!entity.Fields.TryGetValue(segments[i], out var fd))
                    throw new QueryValidationException($"Unknown field '{segments[i]}' on entity '{entity.Name}' (path '{path}')");
                if (i == segments.Length - 1)
                    return new ResolvedField(path, alias, fd.Column, fd, path.Replace('.', '_'));
                if (fd.Type != FieldType.Ref)
                    throw new QueryValidationException($"'{segments[i]}' on '{entity.Name}' is not a reference (path '{path}')");

                prefix = prefix.Length == 0 ? segments[i] : prefix + "." + segments[i];
                if (!_byPath.TryGetValue(prefix, out var target))
                {
                    var targetEntity = _model.Get(fd.RefEntity!);
                    var joinAlias = "j_" + prefix.Replace('.', '_');
                    _joins.Add(new ResolvedJoin(joinAlias, targetEntity.Table, alias, fd.Column, targetEntity.Id.Column));
                    target = (joinAlias, targetEntity);
                    _byPath[prefix] = target;
                }
                alias = target.Alias;
                entity = target.Entity;
            }
            throw new InvalidOperationException("unreachable");
        }
    }
}
