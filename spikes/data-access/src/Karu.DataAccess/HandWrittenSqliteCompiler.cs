using System.Text;

namespace Karu.DataAccess;

/// <summary>
/// A deliberately small own translator for SQLite over the same ResolvedQuery. It exists to show that
/// the IQueryCompiler seam can host a replacement for SqlKata (ADR-0003 exit path). ~100 lines.
/// </summary>
internal sealed class HandWrittenSqliteCompiler : IQueryCompiler
{
    public SqlDialect Dialect => SqlDialect.Sqlite;

    public CompiledQuery Compile(ResolvedQuery rq)
    {
        var from = new StringBuilder();
        var pars = new Dictionary<string, object?>();
        from.Append($" FROM {Q(rq.Table)} AS {Q(rq.RootAlias)}");
        foreach (var j in rq.Joins)
            from.Append($" LEFT JOIN {Q(j.Table)} AS {Q(j.Alias)} ON {Q(j.ParentAlias)}.{Q(j.ForeignKeyColumn)} = {Q(j.Alias)}.{Q(j.TargetIdColumn)}");
        if (rq.Where is not null) from.Append(" WHERE ").Append(Cond(rq.Where, pars));
        var fromSql = from.ToString();
        var countPars = new Dictionary<string, object?>(pars);

        var sb = new StringBuilder("SELECT ");
        sb.Append(string.Join(", ", rq.Select.Select(f => $"{Q(f.TableAlias)}.{Q(f.Column)} AS {Q(f.OutputName)}")));
        sb.Append(fromSql);
        if (rq.OrderBy.Count > 0)
            sb.Append(" ORDER BY ").Append(string.Join(", ",
                rq.OrderBy.Select(s => $"{Q(s.Field.TableAlias)}.{Q(s.Field.Column)}" + (s.Descending ? " DESC" : " ASC"))));
        if (rq.Limit is { } limit)
        {
            sb.Append(" LIMIT ").Append(Bind(limit, pars));
            if (rq.Offset is { } off and > 0) sb.Append(" OFFSET ").Append(Bind(off, pars));
        }

        return new CompiledQuery(
            new CompiledSql(sb.ToString(), pars),
            new CompiledSql("SELECT COUNT(*) AS \"count\"" + fromSql, countPars),
            rq.Select);
    }

    private static string Q(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private static string Bind(object? value, Dictionary<string, object?> pars)
    {
        var name = "p" + pars.Count;
        pars[name] = value;
        return "@" + name;
    }

    private static string Cond(RCondition c, Dictionary<string, object?> p) => c switch
    {
        RAll a => "(" + string.Join(" AND ", a.Items.Select(i => Cond(i, p))) + ")",
        RAny a => "(" + string.Join(" OR ", a.Items.Select(i => Cond(i, p))) + ")",
        RNot n => "NOT (" + Cond(n.Inner, p) + ")",
        RCompare x => Compare(x, p),
        _ => throw new NotSupportedException(c.GetType().Name),
    };

    private static string Compare(RCompare c, Dictionary<string, object?> p)
    {
        var col = $"{Q(c.Field.TableAlias)}.{Q(c.Field.Column)}";
        return c.Op switch
        {
            Op.Eq => $"{col} = {Bind(c.Value, p)}",
            Op.Ne => $"{col} <> {Bind(c.Value, p)}",
            Op.Lt => $"{col} < {Bind(c.Value, p)}",
            Op.Le => $"{col} <= {Bind(c.Value, p)}",
            Op.Gt => $"{col} > {Bind(c.Value, p)}",
            Op.Ge => $"{col} >= {Bind(c.Value, p)}",
            Op.In => $"{col} IN (" + string.Join(", ", ((IEnumerable<object?>)c.Value!).Select(v => Bind(v, p))) + ")",
            Op.Contains or Op.StartsWith => $"{col} LIKE {Bind(c.Value, p)} ESCAPE '{QueryResolver.EscapeChar}'",
            Op.IsNull => (bool)c.Value! ? $"{col} IS NULL" : $"{col} IS NOT NULL",
            _ => throw new NotSupportedException(c.Op.ToString()),
        };
    }
}
