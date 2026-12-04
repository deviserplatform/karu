using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Karu.Data.Schema;

namespace Karu.Data.Sqlite;

/// <summary>
/// Reads <c>sqlite_schema</c> and the <c>pragma_*</c> table-valued functions with the table or index name bound as a
/// parameter (ADR-0042, add-storage-mapping design D12). Only the <c>main</c> schema is read. Check constraints,
/// partial-index predicates and column collations are read from the stored <c>CREATE</c> text, which SQLite has no
/// other catalog for.
/// </summary>
public sealed class SqliteSchemaIntrospector : ISchemaIntrospector
{
    private const string MainSchema = "main";

    private const string ObjectsSql =
        "SELECT type, name, tbl_name, sql FROM sqlite_schema WHERE type IN ('table', 'view', 'index', 'trigger') ORDER BY name";

    private const string ColumnsSql =
        "SELECT name, type, \"notnull\", dflt_value, pk FROM pragma_table_xinfo(@name) WHERE hidden IN (0, 2, 3) ORDER BY cid";

    private const string ForeignKeysSql =
        "SELECT id, seq, \"table\", \"from\", \"to\" FROM pragma_foreign_key_list(@name) ORDER BY id, seq";

    private const string IndexListSql = "SELECT name, \"unique\", origin FROM pragma_index_list(@name) ORDER BY seq";

    private const string IndexInfoSql = "SELECT name FROM pragma_index_info(@name) ORDER BY seqno";

    public DatabaseSchema Read(DbConnection connection, SchemaFilter? filter = null, DbTransaction? transaction = null)
    {
        var schemas = filter?.Schemas ?? [];
        if (schemas.Count > 0 && !schemas.Contains(MainSchema, StringComparer.OrdinalIgnoreCase))
            return new DatabaseSchema([]);

        var objects = Query(connection, transaction, ObjectsSql, [],
            r => (Type: r.GetString(0), Name: r.GetString(1), Table: r.GetString(2), Sql: r.IsDBNull(3) ? null : r.GetString(3)));
        var wanted = filter?.Tables ?? [];
        var tables = new List<SchemaTable>();
        foreach (var o in objects)
        {
            if (o.Type is not ("table" or "view") || o.Name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)) continue;
            if (wanted.Count > 0 && !wanted.Contains(o.Name, StringComparer.OrdinalIgnoreCase)) continue;
            try
            {
                tables.Add(ReadTable(connection, transaction, o.Name, o.Type == "view", o.Sql, objects.Select(x => (x.Type, x.Name, x.Table, x.Sql))));
            }
            catch (DbException) when (o.Type == "view")
            {
                // A view over a dropped table or column cannot be described: it is there with no columns, so a check
                // reports what the model needs from it instead of the whole read failing.
                tables.Add(new SchemaTable(MainSchema, o.Name, true, [], [], [], [], [], false));
            }
        }
        return new DatabaseSchema(tables);
    }

    private static SchemaTable ReadTable(DbConnection connection, DbTransaction? transaction, string name, bool isView,
        string? createSql, IEnumerable<(string Type, string Name, string Table, string? Sql)> objects)
    {
        var raw = Query(connection, transaction, ColumnsSql, [("name", name)], r => (
            Name: r.GetString(0), Type: r.GetString(1), NotNull: r.GetInt64(2) != 0,
            Default: r.IsDBNull(3) ? null : r.GetString(3), Pk: r.GetInt64(4)));
        var indexRows = Query(connection, transaction, IndexListSql, [("name", name)],
            r => (Name: r.GetString(0), Unique: r.GetInt64(1) != 0, Origin: r.GetString(2)));

        var primaryKey = raw.Where(c => c.Pk > 0).OrderBy(c => c.Pk).Select(c => c.Name).ToList();
        // A lone INTEGER primary key of a rowid table is the rowid; a WITHOUT ROWID table has a 'pk' autoindex.
        var rowidKey = !isView && primaryKey.Count == 1 && indexRows.All(i => i.Origin != "pk")
            && raw.First(c => c.Pk > 0).Type.Trim().Equals("INTEGER", StringComparison.OrdinalIgnoreCase);

        var columns = raw.Select(c =>
        {
            var identity = rowidKey && c.Pk > 0;
            var (length, precision, scale) = Sizes(c.Type);
            var family = Family(c.Type);
            return new SchemaColumn(c.Name, c.Type, family,
                family == TypeFamily.Text ? length : null, family == TypeFamily.Decimal ? precision : null,
                family == TypeFamily.Decimal ? scale : null, !c.NotNull && !identity, c.Default, identity,
                isView ? null : Collation(createSql, c.Name));
        }).ToList();

        var foreignKeys = new List<SchemaForeignKey>();
        var fkRows = Query(connection, transaction, ForeignKeysSql, [("name", name)], r => (
            Id: r.GetInt64(0), Table: r.GetString(2), From: r.GetString(3), To: r.IsDBNull(4) ? null : r.GetString(4)));
        foreach (var fk in fkRows.GroupBy(f => f.Id))
        {
            var target = fk.First().Table;
            var targets = fk.Select(f => f.To).ToList();
            if (targets.Any(t => t is null)) // `REFERENCES parent` without columns: the parent's primary key
                targets = Query(connection, transaction, ColumnsSql, [("name", target)], r => (Name: r.GetString(0), Pk: r.GetInt64(4)))
                    .Where(c => c.Pk > 0).OrderBy(c => c.Pk).Select(c => (string?)c.Name).ToList();
            foreignKeys.Add(new SchemaForeignKey(null, fk.Select(f => f.From).ToList(), MainSchema, target, targets.Select(t => t ?? "").ToList()));
        }

        var indexes = new List<SchemaIndex>();
        foreach (var index in indexRows)
        {
            var keyColumns = Query(connection, transaction, IndexInfoSql, [("name", index.Name)],
                r => r.IsDBNull(0) ? "<expression>" : r.GetString(0));
            var indexSql = objects.FirstOrDefault(o => o.Type == "index" && o.Name == index.Name).Sql;
            indexes.Add(new SchemaIndex(index.Name, keyColumns, index.Unique, Predicate(indexSql)));
        }

        var triggers = objects.Any(o => o.Type == "trigger" && o.Table.Equals(name, StringComparison.OrdinalIgnoreCase));
        return new SchemaTable(MainSchema, name, isView, columns, primaryKey, foreignKeys, indexes,
            isView ? [] : Checks(createSql), triggers);
    }

    private static (int? Length, int? Precision, int? Scale) Sizes(string declared)
    {
        var m = Regex.Match(declared, @"\(\s*(\d+)\s*(?:,\s*(\d+)\s*)?\)");
        if (!m.Success) return (null, null, null);
        var first = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return m.Groups[2].Success ? (null, first, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : (first, first, 0);
    }

    /// <summary>Family of a declared type: the four named types first, then the SQLite affinity rules (3.1 of datatype3).</summary>
    internal static TypeFamily Family(string declared)
    {
        var type = Regex.Replace(declared.Trim().ToUpperInvariant(), @"\s*\(.*\)\s*$", "");
        switch (type)
        {
            case "BOOLEAN": return TypeFamily.Boolean;
            case "DATE": return TypeFamily.Date;
            case "DATETIME" or "TIMESTAMP": return TypeFamily.DateTime;
        }
        if (type.Length == 0) return TypeFamily.Other;
        if (type.Contains("INT", StringComparison.Ordinal)) return TypeFamily.Integer;
        if (type.Contains("CHAR", StringComparison.Ordinal) || type.Contains("CLOB", StringComparison.Ordinal)
            || type.Contains("TEXT", StringComparison.Ordinal)) return TypeFamily.Text;
        if (type.Contains("BLOB", StringComparison.Ordinal)) return TypeFamily.Binary;
        if (type.Contains("REAL", StringComparison.Ordinal) || type.Contains("FLOA", StringComparison.Ordinal)
            || type.Contains("DOUB", StringComparison.Ordinal)) return TypeFamily.Real;
        return TypeFamily.Decimal; // NUMERIC affinity
    }

    private static string? Predicate(string? indexSql)
    {
        if (indexSql is null) return null;
        var m = Regex.Match(indexSql, @"\)\s*WHERE\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static string? Collation(string? createSql, string column)
    {
        if (createSql is null) return null;
        var name = Regex.Escape(column);
        var m = Regex.Match(createSql, $@"(?:^|[\s,(])[""\[`]?{name}[""\]`]?\s+[^,]*?\bCOLLATE\s+[""']?(\w+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>The balanced <c>CHECK (...)</c> expressions of a CREATE TABLE text, skipping quotes and comments.</summary>
    private static List<SchemaCheck> Checks(string? createSql)
    {
        var checks = new List<SchemaCheck>();
        if (createSql is null) return checks;
        string? constraint = null, previous = null;
        for (var i = 0; i < createSql.Length;)
        {
            var c = createSql[i];
            if (c is '\'' or '"' or '`' or '[')
            {
                var close = c == '[' ? ']' : c;
                var end = createSql.IndexOf(close, i + 1);
                if (end < 0) break;
                var text = createSql[(i + 1)..end];
                if (previous is not null && previous.Equals("CONSTRAINT", StringComparison.OrdinalIgnoreCase)) constraint = text;
                previous = null;
                i = end + 1;
            }
            else if (c == '-' && i + 1 < createSql.Length && createSql[i + 1] == '-')
            {
                var end = createSql.IndexOf('\n', i);
                i = end < 0 ? createSql.Length : end + 1;
            }
            else if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < createSql.Length && (char.IsLetterOrDigit(createSql[i]) || createSql[i] == '_')) i++;
                var word = createSql[start..i];
                if (previous is not null && previous.Equals("CONSTRAINT", StringComparison.OrdinalIgnoreCase)) constraint = word;
                if (word.Equals("CHECK", StringComparison.OrdinalIgnoreCase))
                {
                    var open = i;
                    while (open < createSql.Length && char.IsWhiteSpace(createSql[open])) open++;
                    if (open < createSql.Length && createSql[open] == '(')
                    {
                        var expression = Balanced(createSql, open, out i);
                        checks.Add(new SchemaCheck(constraint, expression));
                        constraint = null;
                        previous = null;
                        continue;
                    }
                }
                else if (!word.Equals("CONSTRAINT", StringComparison.OrdinalIgnoreCase) && previous is not null
                    && !previous.Equals("CONSTRAINT", StringComparison.OrdinalIgnoreCase))
                    constraint = null;
                previous = word;
            }
            else i++;
        }
        return checks;
    }

    private static string Balanced(string text, int open, out int next)
    {
        var depth = 0;
        var builder = new StringBuilder();
        var i = open;
        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\'' or '"')
            {
                var end = text.IndexOf(c, i + 1);
                if (end < 0) end = text.Length - 1;
                builder.Append(text, i, end - i + 1);
                i = end;
                continue;
            }
            if (c == '(' && depth++ == 0) continue;
            if (c == ')' && --depth == 0) { i++; break; }
            builder.Append(c);
        }
        next = i;
        return builder.ToString().Trim();
    }

    private static List<T> Query<T>(DbConnection connection, DbTransaction? transaction, string sql,
        (string Name, string Value)[] parameters, Func<DbDataReader, T> map)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var p = command.CreateParameter();
            p.ParameterName = name;
            p.Value = value;
            command.Parameters.Add(p);
        }
        var rows = new List<T>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }
}
