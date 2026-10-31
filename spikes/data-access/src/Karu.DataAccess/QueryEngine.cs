using System.Data;
using System.Text.RegularExpressions;
using Dapper;

namespace Karu.DataAccess;

/// <summary>Row-level filter hook (ADR-0018): trusted C# returns an extra condition, or null for "no restriction".</summary>
public delegate Condition? RowFilter(EntityDef entity, RequestContext context);

public sealed record QueryResult(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, long? Total, CompiledQuery? Compiled = null);

/// <summary>The single Dapper execution path, used for compiled and hand-written SQL alike.</summary>
public static class SqlExecutor
{
    public static IReadOnlyList<IDictionary<string, object?>> QueryRaw(IDbConnection conn, CompiledSql sql) =>
        conn.Query(sql.Sql, new DynamicParameters(sql.Parameters))
            .Cast<IDictionary<string, object?>>()
            .ToList();

    public static long Scalar(IDbConnection conn, CompiledSql sql) =>
        conn.ExecuteScalar<long>(sql.Sql, new DynamicParameters(sql.Parameters));
}

public sealed class QueryEngine
{
    private readonly Metamodel _model;
    private readonly IQueryCompiler _compiler;
    private readonly QueryResolver _resolver;
    private readonly List<RowFilter> _rowFilters = [];

    public QueryEngine(Metamodel model, IQueryCompiler compiler)
    {
        _model = model;
        _compiler = compiler;
        _resolver = new QueryResolver(model);
    }

    public void AddRowFilter(RowFilter filter) => _rowFilters.Add(filter);

    public CompiledQuery Compile(QueryRequest request)
    {
        var entity = _model.Get(request.Definition.From);
        var hooks = _rowFilters.Select(f => f(entity, request.Context)).OfType<Condition>().ToList();
        Condition? rowFilter = hooks.Count switch { 0 => null, 1 => hooks[0], _ => new All(hooks) };
        return _compiler.Compile(_resolver.Resolve(request, rowFilter));
    }

    public QueryResult Execute(IDbConnection conn, QueryRequest request)
    {
        var compiled = Compile(request);
        var rows = SqlExecutor.QueryRaw(conn, compiled.Data)
            .Select(r => ConvertRow(r, compiled.Columns))
            .ToList();
        long? total = request.IncludeTotal ? SqlExecutor.Scalar(conn, compiled.Count) : null;
        return new QueryResult(rows, total, compiled);
    }

    private static IReadOnlyDictionary<string, object?> ConvertRow(IDictionary<string, object?> raw, IReadOnlyList<ResolvedField> cols)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var c in cols)
        {
            if (!raw.TryGetValue(c.OutputName, out var v))
                throw new RowConversionException($"Result has no column '{c.OutputName}'");
            row[c.Path] = SqliteValueConverter.FromDb(c.Field.Type, v, c.Path, c.Field.Scale, c.Field.EnumValues);
        }
        return row;
    }
}

/// <summary>Runs developer-written .sql files with declared parameters and result columns, via the same Dapper path.</summary>
public static partial class SqlFileQueries
{
    [GeneratedRegex(@"(?<![@\w])@([A-Za-z_]\w*)")]
    private static partial Regex ParamPattern();

    /// <summary>Load-time check: every @name in the SQL is declared and every declared parameter is used.</summary>
    public static void Validate(SqlFileQueryDefinition def)
    {
        var stripped = Regex.Replace(def.SqlText, @"--[^\n]*|'(?:[^']|'')*'", " ");
        var used = ParamPattern().Matches(stripped).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var undeclared = used.Except(def.Parameters.Keys).ToList();
        var unused = def.Parameters.Keys.Except(used).ToList();
        if (undeclared.Count > 0) throw new QueryValidationException($"{def.Name}: undeclared parameters {string.Join(", ", undeclared)}");
        if (unused.Count > 0) throw new QueryValidationException($"{def.Name}: declared but unused parameters {string.Join(", ", unused)}");
    }

    public static CompiledSql Bind(SqlFileQueryDefinition def, IReadOnlyDictionary<string, object?> args)
    {
        Validate(def);
        var extra = args.Keys.Except(def.Parameters.Keys).ToList();
        if (extra.Count > 0) throw new QueryValidationException($"{def.Name}: unknown parameters {string.Join(", ", extra)}");
        var pars = new Dictionary<string, object?>();
        foreach (var (name, type) in def.Parameters)
        {
            if (!args.TryGetValue(name, out var v)) throw new QueryValidationException($"{def.Name}: missing parameter '{name}'");
            pars[name] = SqliteValueConverter.ToDb(new FieldDef(name, type, "p"), v);
        }
        return new CompiledSql(def.SqlText, pars);
    }

    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Execute(
        IDbConnection conn, SqlFileQueryDefinition def, IReadOnlyDictionary<string, object?> args)
    {
        var sql = Bind(def, args);
        var result = new List<IReadOnlyDictionary<string, object?>>();
        foreach (var raw in SqlExecutor.QueryRaw(conn, sql))
        {
            var missing = def.Columns.Keys.Except(raw.Keys).ToList();
            var extra = raw.Keys.Except(def.Columns.Keys).ToList();
            if (missing.Count > 0 || extra.Count > 0)
                throw new RowConversionException($"{def.Name}: result columns differ from declaration (missing: [{string.Join(", ", missing)}], extra: [{string.Join(", ", extra)}])");
            result.Add(def.Columns.ToDictionary(c => c.Key, c => SqliteValueConverter.FromDb(c.Value, raw[c.Key], $"{def.Name}.{c.Key}")));
        }
        return result;
    }
}
