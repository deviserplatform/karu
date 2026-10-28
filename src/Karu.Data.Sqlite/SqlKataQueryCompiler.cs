using Karu.Data.Dialect;
using Karu.Data.Query;
using SqlKata;
using KataQuery = SqlKata.Query;
using SqlKata.Compilers;

namespace Karu.Data.Sqlite;

/// <summary>Which SqlKata compiler to use. Only SQLite runs; the others exist for golden-SQL tests.</summary>
internal enum KataDialect { Sqlite, PostgreSql, SqlServer }

/// <summary>The only file that references SqlKata. Internal on purpose (ADR-0003).</summary>
internal sealed class SqlKataQueryCompiler : IQueryCompiler
{
    private const string LikeEscape = "\\";
    private readonly Compiler _compiler;

    public SqlKataQueryCompiler(KataDialect dialect = KataDialect.Sqlite)
    {
        _compiler = dialect switch
        {
            KataDialect.Sqlite => new SqliteCompiler(),
            KataDialect.PostgreSql => new PostgresCompiler(),
            KataDialect.SqlServer => new SqlServerCompiler(),
            _ => throw new NotSupportedException(dialect.ToString()),
        };
    }

    public CompiledQuery Compile(ResolvedQuery rq)
    {
        var baseQuery = new KataQuery(rq.Table);
        if (rq.Where is not null) Apply(baseQuery, rq.Where, or: false);

        var data = baseQuery.Clone();
        data.Select(rq.Select.Select(f => f.Column == f.Name ? f.Column : $"{f.Column} as {f.Name}").ToArray());
        foreach (var s in rq.OrderBy)
        {
            if (s.Descending) data.OrderByDesc(s.Field.Column); else data.OrderBy(s.Field.Column);
        }
        data.Limit(rq.Limit);
        data.Offset(rq.Offset);

        var count = baseQuery.Clone().AsCount();
        return new CompiledQuery(ToCompiled(_compiler.Compile(data)), ToCompiled(_compiler.Compile(count)), rq.Select);
    }

    private static CompiledSql ToCompiled(SqlResult r) =>
        new(r.Sql, r.NamedBindings.ToDictionary(kv => kv.Key.TrimStart('@'), kv => (object?)kv.Value));

    private static void Apply(KataQuery q, RCondition c, bool or)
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

    private static void ApplyCompare(KataQuery q, RCompare c)
    {
        var col = c.Field.Column;
        switch (c.Op)
        {
            case Op.Eq: q.Where(col, "=", c.Value); break;
            case Op.Ne: q.Where(col, "<>", c.Value); break;
            case Op.Lt: q.Where(col, "<", c.Value); break;
            case Op.Le: q.Where(col, "<=", c.Value); break;
            case Op.Gt: q.Where(col, ">", c.Value); break;
            case Op.Ge: q.Where(col, ">=", c.Value); break;
            case Op.In: q.WhereIn(col, ((System.Collections.IEnumerable)c.Value!).Cast<object?>().ToList()); break;
            // Value is an already escaped LIKE pattern; caseSensitive: true stops SqlKata wrapping the column in LOWER().
            case Op.Contains or Op.StartsWith:
                q.WhereLike(col, (string)c.Value!, caseSensitive: true, escapeCharacter: LikeEscape);
                break;
            case Op.IsNull:
                if (c.Value is not false) q.WhereNull(col); else q.WhereNotNull(col);
                break;
            default: throw new NotSupportedException(c.Op.ToString());
        }
    }
}
