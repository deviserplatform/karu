using System.Data.Common;
using Karu.Data.Schema;
using Npgsql;
using NpgsqlTypes;

namespace Karu.Data.PostgreSql;

/// <summary>
/// Reads <c>pg_catalog</c> (<c>information_schema</c> hides identity and key order). Every statement is fixed; schema,
/// table and object ids are bound as array parameters (ADR-0042, add-storage-mapping design D12).
/// </summary>
public sealed class PostgreSqlSchemaIntrospector : ISchemaIntrospector
{
    private const string TablesSql = """
        SELECT c.oid::bigint, n.nspname::text, c.relname::text, c.relkind IN ('v', 'm'),
               EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = c.oid AND NOT t.tgisinternal)
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f')
          AND n.nspname = ANY (CASE WHEN cardinality(@schemas) = 0 THEN ARRAY[current_schema()::text] ELSE @schemas END)
          AND (cardinality(@tables) = 0 OR c.relname = ANY (@tables))
        ORDER BY n.nspname, c.relname
        """;

    private const string ColumnsSql = """
        SELECT a.attrelid::bigint, a.attname::text, format_type(a.atttypid, a.atttypmod),
               COALESCE(bt.typname, t.typname)::text, a.atttypmod, a.attnotnull,
               pg_get_expr(d.adbin, d.adrelid), a.attidentity::text, coll.collname::text
        FROM pg_attribute a
        JOIN pg_type t ON t.oid = a.atttypid
        LEFT JOIN pg_type bt ON bt.oid = t.typbasetype AND t.typtype = 'd'
        LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
        LEFT JOIN pg_collation coll ON coll.oid = a.attcollation AND a.attcollation <> t.typcollation
        WHERE a.attrelid::bigint = ANY (@oids) AND a.attnum > 0 AND NOT a.attisdropped
        ORDER BY a.attrelid, a.attnum
        """;

    private const string ConstraintsSql = """
        SELECT con.conrelid::bigint, con.conname::text, con.contype::text,
               ARRAY(SELECT a.attname::text FROM unnest(con.conkey) WITH ORDINALITY k(n, o)
                     JOIN pg_attribute a ON a.attrelid = con.conrelid AND a.attnum = k.n ORDER BY k.o),
               fn.nspname::text, fc.relname::text,
               ARRAY(SELECT a.attname::text FROM unnest(con.confkey) WITH ORDINALITY k(n, o)
                     JOIN pg_attribute a ON a.attrelid = con.confrelid AND a.attnum = k.n ORDER BY k.o),
               pg_get_expr(con.conbin, con.conrelid)
        FROM pg_constraint con
        LEFT JOIN pg_class fc ON fc.oid = con.confrelid
        LEFT JOIN pg_namespace fn ON fn.oid = fc.relnamespace
        WHERE con.conrelid::bigint = ANY (@oids) AND con.contype IN ('p', 'f', 'c')
        ORDER BY con.conrelid, con.conname
        """;

    private const string IndexesSql = """
        SELECT i.indrelid::bigint, ic.relname::text, i.indisunique, pg_get_expr(i.indpred, i.indrelid),
               ARRAY(SELECT CASE WHEN k.n = 0 THEN pg_get_indexdef(i.indexrelid, k.o::int, true)
                                 ELSE (SELECT a.attname::text FROM pg_attribute a WHERE a.attrelid = i.indrelid AND a.attnum = k.n) END
                     FROM unnest(i.indkey::int2[]) WITH ORDINALITY k(n, o) WHERE k.o <= i.indnkeyatts ORDER BY k.o)
        FROM pg_index i
        JOIN pg_class ic ON ic.oid = i.indexrelid
        WHERE i.indrelid::bigint = ANY (@oids) AND i.indisvalid
        ORDER BY i.indrelid, ic.relname
        """;

    private const string SequencesSql = """
        SELECT n.nspname::text, c.relname::text, format_type(s.seqtypid, NULL), dt.relname::text, a.attname::text
        FROM pg_sequence s
        JOIN pg_class c ON c.oid = s.seqrelid
        JOIN pg_namespace n ON n.oid = c.relnamespace
        LEFT JOIN pg_depend d ON d.classid = 'pg_class'::regclass AND d.objid = c.oid
                             AND d.refclassid = 'pg_class'::regclass AND d.deptype IN ('a', 'i')
        LEFT JOIN pg_class dt ON dt.oid = d.refobjid
        LEFT JOIN pg_attribute a ON a.attrelid = d.refobjid AND a.attnum = d.refobjsubid
        WHERE n.nspname = ANY (CASE WHEN cardinality(@schemas) = 0 THEN ARRAY[current_schema()::text] ELSE @schemas END)
        ORDER BY n.nspname, c.relname
        """;

    public DatabaseSchema Read(DbConnection connection, SchemaFilter? filter = null, DbTransaction? transaction = null)
    {
        var schemas = (filter?.Schemas ?? []).ToArray();
        var names = (filter?.Tables ?? []).ToArray();

        var tables = Query(connection, transaction, TablesSql, [("schemas", schemas), ("tables", names)],
            r => (Oid: r.GetInt64(0), Schema: r.GetString(1), Name: r.GetString(2), IsView: r.GetBoolean(3), Triggers: r.GetBoolean(4)));
        var oids = tables.Select(t => t.Oid).ToArray();

        var columns = Query(connection, transaction, ColumnsSql, [("oids", oids)], r => (
            Oid: r.GetInt64(0), Column: Column(r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetBoolean(5),
                r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8))));
        var constraints = Query(connection, transaction, ConstraintsSql, [("oids", oids)], r => (
            Oid: r.GetInt64(0), Name: r.GetString(1), Kind: r.GetString(2), Columns: (string[])r.GetValue(3),
            TargetSchema: r.IsDBNull(4) ? null : r.GetString(4), TargetTable: r.IsDBNull(5) ? null : r.GetString(5),
            TargetColumns: (string[])r.GetValue(6), Expression: r.IsDBNull(7) ? null : r.GetString(7)));
        var indexes = Query(connection, transaction, IndexesSql, [("oids", oids)], r => (
            Oid: r.GetInt64(0), Index: new SchemaIndex(r.GetString(1), (string[])r.GetValue(4), r.GetBoolean(2),
                r.IsDBNull(3) ? null : r.GetString(3))));
        var sequences = Query(connection, transaction, SequencesSql, [("schemas", schemas)], r => new SchemaSequence(
            r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)));

        var result = tables.Select(t => new SchemaTable(
            t.Schema, t.Name, t.IsView,
            columns.Where(c => c.Oid == t.Oid).Select(c => c.Column).ToList(),
            constraints.Where(c => c.Oid == t.Oid && c.Kind == "p").Select(c => (IReadOnlyList<string>)c.Columns).FirstOrDefault() ?? [],
            constraints.Where(c => c.Oid == t.Oid && c.Kind == "f")
                .Select(c => new SchemaForeignKey(c.Name, c.Columns, c.TargetSchema!, c.TargetTable!, c.TargetColumns)).ToList(),
            indexes.Where(i => i.Oid == t.Oid).Select(i => i.Index).ToList(),
            constraints.Where(c => c.Oid == t.Oid && c.Kind == "c").Select(c => new SchemaCheck(c.Name, c.Expression ?? "")).ToList(),
            t.Triggers)).ToList();
        return new DatabaseSchema(result, sequences);
    }

    private static SchemaColumn Column(string name, string nativeType, string typeName, int typmod, bool notNull,
        string? defaultExpression, string identity, string? collation)
    {
        int? length = null, precision = null, scale = null;
        switch (typeName)
        {
            case "varchar" or "bpchar" when typmod >= 4: length = typmod - 4; break;
            case "numeric" when typmod >= 4:
                precision = ((typmod - 4) >> 16) & 0xffff;
                scale = (typmod - 4) & 0xffff;
                break;
        }
        var isIdentity = identity is "a" or "d"
            || (defaultExpression?.StartsWith("nextval(", StringComparison.Ordinal) ?? false);
        return new SchemaColumn(name, nativeType, Family(typeName), length, precision, scale, !notNull, defaultExpression, isIdentity, collation);
    }

    private static TypeFamily Family(string typeName) => typeName switch
    {
        "int2" or "int4" or "int8" or "oid" => TypeFamily.Integer,
        "numeric" or "money" => TypeFamily.Decimal,
        "float4" or "float8" => TypeFamily.Real,
        "text" or "varchar" or "bpchar" or "char" or "name" or "citext" => TypeFamily.Text,
        "bool" => TypeFamily.Boolean,
        "date" => TypeFamily.Date,
        "timestamp" or "timestamptz" => TypeFamily.DateTime,
        "uuid" => TypeFamily.Uuid,
        "bytea" => TypeFamily.Binary,
        "json" or "jsonb" => TypeFamily.Json,
        _ => TypeFamily.Other,
    };

    private static List<T> Query<T>(DbConnection connection, DbTransaction? transaction, string sql,
        (string Name, object Value)[] parameters, Func<DbDataReader, T> map)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var type = value is long[] ? NpgsqlDbType.Array | NpgsqlDbType.Bigint : NpgsqlDbType.Array | NpgsqlDbType.Text;
            command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });
        }
        var rows = new List<T>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }
}
