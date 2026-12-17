using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Query;
using global::SqlKata;
using global::SqlKata.Compilers;
using KataQuery = global::SqlKata.Query;

namespace Karu.Data.SqlKata;

/// <summary>Which SqlKata compiler to use. SQLite and PostgreSQL run; SQL Server exists for golden-SQL tests.</summary>
public enum KataDialect { Sqlite, PostgreSql, SqlServer }

/// <summary>
/// The only file that references SqlKata (ADR-0003). Public so providers can use it; its API takes and returns only
/// platform types, and SqlKata itself stays a compile-private dependency of this project. Renders a resolved query as is:
/// <c>FROM table AS t0</c>, one LEFT JOIN per resolved join, alias-qualified columns, output names <c>c0, c1, ...</c>.
/// Soft delete, joins and LIKE escaping are decided by the resolver, not here.
/// </summary>
public sealed class SqlKataQueryCompiler : IQueryCompiler
{
    private const string AsciiUpper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string AsciiLowerLetters = "abcdefghijklmnopqrstuvwxyz";

    private readonly KataDialect _dialect;
    private readonly Compiler _compiler;
    private readonly PlatformQueryCompiler _platform;
    private readonly int? _maxParameters;

    /// <param name="maxParameters">The most values one statement may bind; null for no limit. Only the SQL Server provider
    /// passes it. <see cref="Compile(ResolvedQuery)"/> throws <see cref="TooManyValuesException"/> above it.</param>
    public SqlKataQueryCompiler(KataDialect dialect = KataDialect.Sqlite, PlatformNames? names = null, int? maxParameters = null)
    {
        _dialect = dialect;
        _maxParameters = maxParameters;
        _platform = new PlatformQueryCompiler(dialect, names);
        _compiler = dialect switch
        {
            KataDialect.Sqlite => new SqliteCompiler(),
            KataDialect.PostgreSql => new PostgresCompiler(),
            KataDialect.SqlServer => new SqlServerCompiler(),
            _ => throw new NotSupportedException(dialect.ToString()),
        };
    }

    public CompiledSql Compile(PlatformQuery query) => _platform.Compile(query);
    public CompiledSql Compile(PlatformUpdate update) => _platform.Compile(update);
    public CompiledSql Compile(ApprovalPendingQuery query) => _platform.Compile(query);

    public CompiledQuery Compile(ResolvedQuery rq)
    {
        var baseQuery = new KataQuery($"{Qualified(rq.Schema, rq.Table)} as {rq.RootAlias}");
        foreach (var j in rq.Joins)
            baseQuery.LeftJoin($"{Qualified(j.Schema, j.Table)} as {j.Alias}", $"{j.ParentAlias}.{j.ForeignKeyColumn}", $"{j.Alias}.{j.TargetIdColumn}");
        // A top-level AND is applied item by item, so the live-row filter stays a plain first condition.
        if (rq.Where is RAll top) foreach (var item in top.Items) Apply(baseQuery, item, or: false);
        else if (rq.Where is not null) Apply(baseQuery, rq.Where, or: false);

        var data = baseQuery.Clone();
        data.Select(rq.Select.Select(f => $"{Col(f)} as {f.OutputName}").ToArray());
        foreach (var s in rq.OrderBy)
        {
            // A string key sorts in byte order on PostgreSQL whatever collation its column has (add-record-keys D9); SQLite's
            // default text order is already byte order, and int and uuid keys sort natively.
            var collate = _dialect == KataDialect.PostgreSql && IsStringKey(s.Field.Field) ? " COLLATE \"C\"" : "";
            // SQLite sorts NULL first ascending and last descending; PostgreSQL does the opposite, so say it explicitly.
            if (_dialect == KataDialect.PostgreSql && s.Field.Field.Type != Karu.Metamodel.FieldType.Id)
                data.OrderByRaw($"[{s.Field.TableAlias}].[{s.Field.Column}]{collate} {(s.Descending ? "DESC NULLS LAST" : "NULLS FIRST")}");
            else if (collate.Length > 0)
                data.OrderByRaw($"[{s.Field.TableAlias}].[{s.Field.Column}]{collate}{(s.Descending ? " DESC" : "")}");
            else if (s.Descending) data.OrderByDesc(Col(s.Field));
            else data.OrderBy(Col(s.Field));
        }
        if (rq.Limit is { } limit) data.Limit(limit);
        if (rq.Offset is { } offset) data.Offset(offset);

        var count = baseQuery.Clone().AsCount();
        var dataSql = ToCompiled(_compiler.Compile(data));
        var countSql = ToCompiled(_compiler.Compile(count));
        if (_maxParameters is { } max)
        {
            var needed = Math.Max(dataSql.Parameters.Count, countSql.Parameters.Count);
            if (needed > max) throw new TooManyValuesException(needed, max);
        }
        return new CompiledQuery(dataSql, countSql, rq.Select);
    }

    /// <summary>SqlKata quotes each dotted part, so a mapped table renders as <c>"schema"."table"</c> (mixed case kept).</summary>
    internal static string Qualified(string? schema, string table) => schema is null ? table : $"{schema}.{table}";

    /// <summary>The raw SQL of "<paramref name="alias"/>.<paramref name="column"/> is not true" (a null flag is live):
    /// <c>IS NOT TRUE</c> on PostgreSQL, <c>IS NOT 1</c> on SQLite, and the equivalent for SQL Server's golden tests.</summary>
    internal static string NotTrueSql(KataDialect dialect, string alias, string column) => dialect switch
    {
        KataDialect.PostgreSql => $"[{alias}].[{column}] IS NOT TRUE",
        KataDialect.Sqlite => $"[{alias}].[{column}] IS NOT 1",
        KataDialect.SqlServer => $"([{alias}].[{column}] IS NULL OR [{alias}].[{column}] <> 1)",
        _ => throw new NotSupportedException(dialect.ToString()),
    };

    /// <summary>True for the id field of a string key and for a reference to one.</summary>
    private static bool IsStringKey(Karu.Metamodel.FieldDef field) => field.Type switch
    {
        Karu.Metamodel.FieldType.Id => field.KeyType == Karu.Metamodel.KeyType.String,
        Karu.Metamodel.FieldType.Ref => field.Target?.KeyType == Karu.Metamodel.KeyType.String,
        _ => false,
    };

    private static string Col(ResolvedField f) => $"{f.TableAlias}.{f.Column}";

    private static CompiledSql ToCompiled(SqlResult r) =>
        new(r.Sql, r.NamedBindings.ToDictionary(kv => kv.Key.TrimStart('@'), kv => (object?)kv.Value));

    private void Apply(KataQuery q, RCondition c, bool or)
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
            case RNotTrue notTrue:
                target.WhereRaw(NotTrueSql(_dialect, notTrue.Field.TableAlias, notTrue.Field.Column));
                break;
            default:
                throw new NotSupportedException(c.GetType().Name);
        }
    }

    private void ApplyCompare(KataQuery q, RCompare c)
    {
        var col = Col(c.Field);
        switch (c.Op)
        {
            case Op.Eq: q.Where(col, "=", c.Value); break;
            case Op.Ne: q.Where(col, "<>", c.Value); break;
            case Op.Lt: q.Where(col, "<", c.Value); break;
            case Op.Le: q.Where(col, "<=", c.Value); break;
            case Op.Gt: q.Where(col, ">", c.Value); break;
            case Op.Ge: q.Where(col, ">=", c.Value); break;
            case Op.In: q.WhereIn(col, ((System.Collections.IEnumerable)c.Value!).Cast<object?>().ToList()); break;
            case Op.Contains or Op.StartsWith:
                ApplyTextMatch(q, c.Field, (string)c.Value!);
                break;
            case Op.IsNull:
                if (c.Value is not false) q.WhereNull(col); else q.WhereNotNull(col);
                break;
            default: throw new NotSupportedException(c.Op.ToString());
        }
    }

    /// <summary>
    /// ADR-0002 text match on an already escaped LIKE pattern: ASCII letters ignore case, every other character is exact.
    /// SQLite's LIKE folds ASCII only, and caseSensitive: true stops SqlKata wrapping the column in LOWER(). PostgreSQL's
    /// and SQL Server's (BIN2 collation) LIKE is case-sensitive, so the column is folded with translate() and the pattern is ASCII-lowered here (ILIKE and
    /// lower() would fold non-ASCII letters too).
    /// </summary>
    private void ApplyTextMatch(KataQuery q, ResolvedField field, string pattern)
    {
        if (_dialect == KataDialect.SqlServer)
            // A bracket opens a character class in SQL Server's LIKE; the resolver escapes only \\, % and _, so escape [ here.
            q.WhereRaw(
                $"translate([{field.TableAlias}].[{field.Column}], '{AsciiUpper}', '{AsciiLowerLetters}') LIKE ? ESCAPE '{LikePattern.EscapeChar}'",
                AsciiLower(pattern).Replace("[", LikePattern.EscapeChar + "[", StringComparison.Ordinal));
        else if (_dialect == KataDialect.PostgreSql)
            q.WhereRaw(
                $"translate([{field.TableAlias}].[{field.Column}], '{AsciiUpper}', '{AsciiLowerLetters}') LIKE ? ESCAPE '{LikePattern.EscapeChar}'",
                AsciiLower(pattern));
        else
            q.WhereLike(Col(field), pattern, caseSensitive: true, escapeCharacter: LikePattern.EscapeChar);
    }

    /// <summary>Lowers only A-Z, so escape sequences in the pattern stay valid.</summary>
    private static string AsciiLower(string s) =>
        string.Create(s.Length, s, (span, src) =>
        {
            for (var i = 0; i < src.Length; i++) span[i] = src[i] is >= 'A' and <= 'Z' ? (char)(src[i] + 32) : src[i];
        });
}
