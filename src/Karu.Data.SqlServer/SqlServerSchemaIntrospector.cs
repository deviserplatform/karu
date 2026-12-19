using System.Data.Common;
using System.Text;
using Karu.Data.Schema;
using Microsoft.Data.SqlClient;

namespace Karu.Data.SqlServer;

/// <summary>
/// Reads the <c>sys</c> catalog views. Every statement is fixed and the schema is bound as a parameter; table names are
/// matched in C# after reading, so no name is ever concatenated into SQL (ADR-0042, add-sqlserver-existing-databases design D4).
/// </summary>
public sealed class SqlServerSchemaIntrospector : ISchemaIntrospector
{
    private const string TablesSql = """
        SELECT o.object_id, s.name, o.name, CAST(CASE WHEN o.type = 'V' THEN 1 ELSE 0 END AS bit),
               CAST(CASE WHEN EXISTS (SELECT 1 FROM sys.triggers t WHERE t.parent_id = o.object_id AND t.is_disabled = 0 AND t.is_ms_shipped = 0)
                         THEN 1 ELSE 0 END AS bit)
        FROM sys.objects o
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND s.name = COALESCE(@schema, SCHEMA_NAME())
        ORDER BY o.name
        """;

    private const string ColumnsSql = """
        SELECT c.object_id, c.name, COALESCE(st.name, t.name), c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity,
               c.is_computed, c.collation_name, d.definition
        FROM sys.columns c
        JOIN sys.objects o ON o.object_id = c.object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.types t ON t.user_type_id = c.user_type_id
        LEFT JOIN sys.types st ON st.user_type_id = t.system_type_id AND t.is_user_defined = 1
        LEFT JOIN sys.default_constraints d ON d.parent_object_id = c.object_id AND d.parent_column_id = c.column_id
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND s.name = COALESCE(@schema, SCHEMA_NAME())
        ORDER BY c.object_id, c.column_id
        """;

    private const string IndexesSql = """
        SELECT i.object_id, i.index_id, i.name, i.is_unique, i.is_primary_key, i.filter_definition, ic.key_ordinal, col.name
        FROM sys.indexes i
        JOIN sys.objects o ON o.object_id = i.object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        JOIN sys.columns col ON col.object_id = ic.object_id AND col.column_id = ic.column_id
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND s.name = COALESCE(@schema, SCHEMA_NAME())
          AND i.type > 0 AND i.is_hypothetical = 0 AND i.is_disabled = 0 AND ic.is_included_column = 0 AND ic.key_ordinal > 0
        ORDER BY i.object_id, i.name, ic.key_ordinal
        """;

    private const string ForeignKeysSql = """
        SELECT fk.parent_object_id, fk.name, fk.object_id, fkc.constraint_column_id, pc.name, rs.name, ro.name, rc.name
        FROM sys.foreign_keys fk
        JOIN sys.objects o ON o.object_id = fk.parent_object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
        JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
        JOIN sys.objects ro ON ro.object_id = fkc.referenced_object_id
        JOIN sys.schemas rs ON rs.schema_id = ro.schema_id
        JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
        WHERE o.is_ms_shipped = 0 AND s.name = COALESCE(@schema, SCHEMA_NAME())
        ORDER BY fk.parent_object_id, fk.name, fkc.constraint_column_id
        """;

    private const string ChecksSql = """
        SELECT ck.parent_object_id, ck.name, ck.definition
        FROM sys.check_constraints ck
        JOIN sys.objects o ON o.object_id = ck.parent_object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        WHERE o.is_ms_shipped = 0 AND s.name = COALESCE(@schema, SCHEMA_NAME())
        ORDER BY ck.parent_object_id, ck.name
        """;

    private const string SequencesSql = """
        SELECT s.name, q.name, COALESCE(st.name, t.name)
        FROM sys.sequences q
        JOIN sys.schemas s ON s.schema_id = q.schema_id
        JOIN sys.types t ON t.user_type_id = q.user_type_id
        LEFT JOIN sys.types st ON st.user_type_id = t.system_type_id AND t.is_user_defined = 1
        WHERE q.is_ms_shipped = 0 AND s.name = COALESCE(@schema, SCHEMA_NAME())
        ORDER BY s.name, q.name
        """;

    public DatabaseSchema Read(DbConnection connection, SchemaFilter? filter = null, DbTransaction? transaction = null)
    {
        // null binds as DBNull: the statements then use SCHEMA_NAME(), the connection's default schema.
        var schemas = (filter?.Schemas ?? []).Distinct(StringComparer.Ordinal).Select(s => (string?)s).ToList();
        if (schemas.Count == 0) schemas.Add(null);
        var wanted = filter?.Tables is { Count: > 0 } names ? new HashSet<string>(names, StringComparer.OrdinalIgnoreCase) : null;   // catalogue names compare case-insensitively (D9)

        var tables = new List<SchemaTable>();
        var sequences = new List<SchemaSequence>();
        foreach (var schema in schemas)
        {
            var found = Query(connection, transaction, TablesSql, schema, r => (
                Id: r.GetInt32(0), Schema: r.GetString(1), Name: r.GetString(2), IsView: r.GetBoolean(3), Triggers: r.GetBoolean(4)));
            var columns = Query(connection, transaction, ColumnsSql, schema, r => (
                Id: r.GetInt32(0), Column: Column(r.GetString(1), r.GetString(2), r.GetInt16(3), r.GetByte(4), r.GetByte(5), r.GetBoolean(6),
                    r.GetBoolean(7), r.GetBoolean(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10))));
            var indexes = Query(connection, transaction, IndexesSql, schema, r => (
                Id: r.GetInt32(0), IndexId: r.GetInt32(1), Name: r.GetString(2), Unique: r.GetBoolean(3), Primary: r.GetBoolean(4),
                Predicate: r.IsDBNull(5) ? null : r.GetString(5), Column: r.GetString(7)));
            var foreignKeys = Query(connection, transaction, ForeignKeysSql, schema, r => (
                Id: r.GetInt32(0), Name: r.GetString(1), Key: r.GetInt32(2), Column: r.GetString(4),
                TargetSchema: r.GetString(5), TargetTable: r.GetString(6), TargetColumn: r.GetString(7)));
            var checks = Query(connection, transaction, ChecksSql, schema, r => (
                Id: r.GetInt32(0), Check: new SchemaCheck(r.GetString(1), r.GetString(2))));
            sequences.AddRange(Query(connection, transaction, SequencesSql, schema, r =>
                new SchemaSequence(r.GetString(0), r.GetString(1), r.GetString(2), null, null)));

            foreach (var t in found)
            {
                if (wanted is not null && !wanted.Contains(t.Name)) continue;
                var own = indexes.Where(i => i.Id == t.Id).GroupBy(i => (i.IndexId, i.Name, i.Unique, i.Primary, i.Predicate)).ToList();
                tables.Add(new SchemaTable(
                    t.Schema, t.Name, t.IsView,
                    columns.Where(c => c.Id == t.Id).Select(c => c.Column).ToList(),
                    own.Where(g => g.Key.Primary).Select(g => (IReadOnlyList<string>)g.Select(i => i.Column).ToList()).FirstOrDefault() ?? [],
                    foreignKeys.Where(f => f.Id == t.Id).GroupBy(f => (f.Key, f.Name, f.TargetSchema, f.TargetTable))
                        .Select(g => new SchemaForeignKey(g.Key.Name, g.Select(f => f.Column).ToList(), g.Key.TargetSchema, g.Key.TargetTable,
                            g.Select(f => f.TargetColumn).ToList())).ToList(),
                    own.Select(g => new SchemaIndex(g.Key.Name, g.Select(i => i.Column).ToList(), g.Key.Unique, g.Key.Predicate)).ToList(),
                    checks.Where(c => c.Id == t.Id).Select(c => c.Check).ToList(),
                    t.Triggers));
            }
        }
        tables.Sort((a, b) =>
        {
            var bySchema = string.CompareOrdinal(a.Schema, b.Schema);
            return bySchema != 0 ? bySchema : string.CompareOrdinal(a.Name, b.Name);
        });
        return new DatabaseSchema(tables, sequences);
    }

    private static SchemaColumn Column(string name, string type, short maxLength, byte precision, byte scale, bool nullable,
        bool identity, bool computed, string? collation, string? defaultText)
    {
        var isRowVersion = type == "timestamp";
        var nativeType = type;
        int? length = null, prec = null, sc = null;
        switch (type)
        {
            case "char" or "varchar":
                length = maxLength < 0 ? null : maxLength;
                nativeType = $"{type}({(maxLength < 0 ? "max" : maxLength.ToString(System.Globalization.CultureInfo.InvariantCulture))})";
                break;
            case "nchar" or "nvarchar":
                length = maxLength < 0 ? null : maxLength / 2;
                nativeType = $"{type}({(maxLength < 0 ? "max" : (maxLength / 2).ToString(System.Globalization.CultureInfo.InvariantCulture))})";
                break;
            case "decimal" or "numeric":
                prec = precision; sc = scale;
                nativeType = $"{type}({precision},{scale})";
                break;
            case "money": prec = 19; sc = 4; break;
            case "smallmoney": prec = 10; sc = 4; break;
            case "datetime2" or "datetimeoffset" or "time":
                nativeType = $"{type}({scale})";
                break;
            case "timestamp": nativeType = "rowversion"; break;
        }
        return new SchemaColumn(name, nativeType, Family(type), length, prec, sc, nullable, defaultText is null ? null : Unwrap(defaultText),
            identity, collation, computed || isRowVersion);
    }

    private static TypeFamily Family(string type) => type switch
    {
        "tinyint" or "smallint" or "int" or "bigint" => TypeFamily.Integer,
        "decimal" or "numeric" or "money" or "smallmoney" => TypeFamily.Decimal,
        "float" or "real" => TypeFamily.Real,
        "char" or "varchar" or "nchar" or "nvarchar" or "text" or "ntext" => TypeFamily.Text,
        "bit" => TypeFamily.Boolean,
        "date" => TypeFamily.Date,
        "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" => TypeFamily.DateTime,
        "uniqueidentifier" => TypeFamily.Uuid,
        "binary" or "varbinary" or "image" or "timestamp" or "rowversion" => TypeFamily.Binary,
        _ => TypeFamily.Other,
    };

    /// <summary>Removes the parentheses SQL Server wraps around a default for as long as one pair encloses the whole text.</summary>
    internal static string Unwrap(string text)
    {
        var s = text.Trim();
        while (s.Length >= 2 && s[0] == '(' && s[^1] == ')' && EnclosesAll(s)) s = s[1..^1].Trim();
        return s;
    }

    private static bool EnclosesAll(string s)
    {
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\'' || c == '[' || c == '"')
            {
                var close = c == '[' ? ']' : c;
                i++;
                while (i < s.Length)
                {
                    if (s[i] == close)
                    {
                        if (i + 1 < s.Length && s[i + 1] == close) { i += 2; continue; }
                        break;
                    }
                    i++;
                }
            }
            else if (c == '(') depth++;
            else if (c == ')' && --depth == 0 && i < s.Length - 1) return false;
        }
        return depth == 0;
    }

    private static List<T> Query<T>(DbConnection connection, DbTransaction? transaction, string sql, string? schema, Func<DbDataReader, T> map)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.Add(new SqlParameter("@schema", System.Data.SqlDbType.NVarChar, 128) { Value = (object?)schema ?? DBNull.Value });
        var rows = new List<T>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }
}
