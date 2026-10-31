using SqlKata;
using SqlKata.Compilers;

namespace Karu.DataAccess;

/// <summary>The only file that references SqlKata. Internal on purpose.</summary>
internal sealed class SqlKataQueryCompiler : IQueryCompiler
{
    private readonly Compiler _compiler;
    public SqlDialect Dialect { get; }

    public SqlKataQueryCompiler(SqlDialect dialect)
    {
        Dialect = dialect;
        _compiler = dialect switch
        {
            SqlDialect.Sqlite => new SqliteCompiler(),
            _ => throw new NotSupportedException(dialect.ToString()),
        };
    }

    public CompiledQuery Compile(ResolvedQuery rq)
    {
        var baseQuery = new Query($"{rq.Table} as {rq.RootAlias}");
        foreach (var j in rq.Joins)
            baseQuery.LeftJoin($"{j.Table} as {j.Alias}", $"{j.ParentAlias}.{j.ForeignKeyColumn}", $"{j.Alias}.{j.TargetIdColumn}");
        if (rq.Where is not null) Apply(baseQuery, rq.Where, or: false);

        var data = baseQuery.Clone();
        data.Select(rq.Select.Select(f => $"{f.TableAlias}.{f.Column} as {f.OutputName}").ToArray());
        foreach (var s in rq.OrderBy)
        {
            var col = $"{s.Field.TableAlias}.{s.Field.Column}";
            if (s.Descending) data.OrderByDesc(col); else data.OrderBy(col);
        }
        if (rq.Limit is { } limit) data.Limit(limit);
        if (rq.Offset is { } offset and > 0) data.Offset(offset);

        var count = baseQuery.Clone().AsCount();
        return new CompiledQuery(ToCompiled(_compiler.Compile(data)), ToCompiled(_compiler.Compile(count)), rq.Select);
    }

    private static CompiledSql ToCompiled(SqlResult r) =>
        new(r.Sql, r.NamedBindings.ToDictionary(kv => kv.Key.TrimStart('@'), kv => (object?)kv.Value));

    private static void Apply(Query q, RCondition c, bool or)
    {
        var target = or ? q.Or() : q;
        switch (c)
        {
            case RAll all:
                target.Where(g => { foreach (var i in all.Items) Apply(g, i, or: false); return g; });
                break;
            case RAny any:
                target.Where(g =>
                {
                    for (var i = 0; i < any.Items.Count; i++) Apply(g, any.Items[i], or: i > 0);
                    return g;
                });
                break;
            case RNot not:
                target.Not().Where(g => { Apply(g, not.Inner, or: false); return g; });
                break;
            case RCompare cmp:
                ApplyCompare(target, cmp);
                break;
            default:
                throw new NotSupportedException(c.GetType().Name);
        }
    }

    private static void ApplyCompare(Query q, RCompare c)
    {
        var col = $"{c.Field.TableAlias}.{c.Field.Column}";
        switch (c.Op)
        {
            case Op.Eq: q.Where(col, "=", c.Value); break;
            case Op.Ne: q.Where(col, "<>", c.Value); break;
            case Op.Lt: q.Where(col, "<", c.Value); break;
            case Op.Le: q.Where(col, "<=", c.Value); break;
            case Op.Gt: q.Where(col, ">", c.Value); break;
            case Op.Ge: q.Where(col, ">=", c.Value); break;
            case Op.In: q.WhereIn(col, (IEnumerable<object?>)c.Value!); break;
            // Value is already a fully escaped LIKE pattern. WhereLike passes it through unchanged;
            // caseSensitive: true stops SqlKata from wrapping the column in LOWER().
            case Op.Contains or Op.StartsWith:
                q.WhereLike(col, c.Value, caseSensitive: true, escapeCharacter: QueryResolver.EscapeChar);
                break;
            case Op.IsNull:
                if ((bool)c.Value!) q.WhereNull(col); else q.WhereNotNull(col);
                break;
            default: throw new NotSupportedException(c.Op.ToString());
        }
    }
}
