using Karu.Metamodel;
using Karu.Model.Yaml;

namespace Karu.Model;

public static partial class MetamodelBuilder
{
    // ---- sql queries and query parameters (design D3, D5, D8) ----
    // Both builders read validated YAML: input the load rules would have refused throws InvalidOperationException
    // ("Unvalidated ..."), as the other builders do. A model with errors is never built.

    /// <summary>The sql queries of one feature: queries whose body has a <c>sql</c> key, in declaration order. Each gets its
    /// <c>File</c>, its parameters (<see cref="BuildParams"/>), its columns (a synthetic field per column: type, column
    /// <c>Naming.Column</c> of the name, label <c>&lt;feature&gt;.queries.&lt;Query&gt;.columns.&lt;column&gt;</c> with text
    /// <c>Naming.LabelText(name)</c>, scale 2 for a decimal unless given), qualified <c>Reads</c> (Catalogue.Product),
    /// <c>Unfiltered</c>, <c>MaxRows</c> (default 1000), the <c>Roles</c> of its permission entry, and <c>Files</c> keyed by
    /// dialect name from every <c>&lt;File&gt;.&lt;dialect&gt;.sql</c> of <paramref name="loaded"/> (the load rules
    /// require one per declared dialect).</summary>
    /// <exception cref="InvalidOperationException">A query the load rules would have refused (unknown column type, a reads
    /// item naming no entity, no sql file).</exception>
    static IReadOnlyList<SqlQueryDef> BuildSqlQueries(LoadedFeature loaded, YMap root, IReadOnlyDictionary<string, EntityDef> entities)
    {
        var result = new List<SqlQueryDef>();
        var permissions = root["permissions"] as YMap;
        foreach (var (key, node) in (root["queries"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap q || !IsSqlQuery(q)) continue;
            var name = key.Value;
            var file = Text(q["sql"]);
            var columns = new List<SqlColumnDef>();
            foreach (var (column, spec) in (q["columns"] as YMap)?.Entries ?? [])
                columns.Add(new SqlColumnDef(column.Value, BuildColumnField(loaded.Folder, name, column.Value, spec)));
            var reads = new List<string>();
            foreach (var item in (q["reads"] as YSeq)?.Items ?? [])
            {
                var qualified = Qualify(loaded.Folder, Text(item));
                if (!entities.ContainsKey(qualified))
                    throw new InvalidOperationException($"Unvalidated sql query '{name}': reads names no entity '{qualified}'");
                if (!reads.Contains(qualified)) reads.Add(qualified);
            }
            var files = new SortedDictionary<string, SqlFileDef>(StringComparer.Ordinal);
            var prefix = file + ".";
            foreach (var (fileName, sql) in loaded.SqlFiles)
            {
                if (!fileName.StartsWith(prefix, StringComparison.Ordinal) || !fileName.EndsWith(".sql", StringComparison.Ordinal)) continue;
                var dialect = fileName[prefix.Length..^".sql".Length];
                if (dialect.Length > 0 && dialect.All(char.IsAsciiLetterLower)) files[dialect] = new SqlFileDef(sql.Path, sql.Text);
            }
            var maxRows = q["maxRows"] is YScalar m ? int.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) : SqlQueryDef.DefaultMaxRows;
            result.Add(new SqlQueryDef(name, loaded.Folder, file,
                BuildParams(loaded.Folder, name, q["params"] as YMap, entities), columns, reads, Bool(q["unfiltered"]), maxRows,
                Roles(permissions?[name]), files));
        }
        return result;
    }

    /// <summary>The synthetic field of a result column: name, type from the YAML (a decimal's scale defaults to
    /// <see cref="SqlQueryDef.DefaultScale"/>), column <c>Naming.Column(name)</c>, label
    /// <c>&lt;feature&gt;.queries.&lt;Query&gt;.columns.&lt;name&gt;</c>.</summary>
    static FieldDef BuildColumnField(string feature, string query, string name, YNode? spec)
    {
        var type = spec is YMap m ? OptionalText(m["type"]) : OptionalText(spec);
        var fieldType = type switch
        {
            "string" => FieldType.String,
            "int" => FieldType.Int,
            "decimal" => FieldType.Decimal,
            "bool" => FieldType.Bool,
            "date" => FieldType.Date,
            "datetime" => FieldType.DateTime,
            _ => throw new InvalidOperationException($"Unvalidated column '{name}' of query '{query}': unknown type '{type}'"),
        };
        var scale = spec is YMap { } sm && sm["scale"] is YScalar sc ? int.Parse(sc.Value, System.Globalization.CultureInfo.InvariantCulture) : SqlQueryDef.DefaultScale;
        return new FieldDef(name, fieldType, Naming.Column(name), new Label($"{feature}.queries.{query}.columns.{name}", Naming.LabelText(name)), scale: scale);
    }

    /// <summary>True when a query body is a sql query (it has a <c>sql</c> key).</summary>
    static bool IsSqlQuery(YMap query) => query["sql"] != null;

    /// <summary>The parameters of one query in declaration order: a synthetic field per parameter carrying the type
    /// (and, for <c>ref</c>, the target resolved through <paramref name="entities"/>), column <c>Naming</c> of the name,
    /// and the label <c>&lt;feature&gt;.queries.&lt;Query&gt;.params.&lt;name&gt;</c> with text
    /// <c>Naming.LabelText(name)</c>. Null <paramref name="params"/> gives an empty list.</summary>
    /// <exception cref="InvalidOperationException">A parameter that is not a map, has both or neither of type and ref, an
    /// unknown type, or a ref that names no entity of <paramref name="entities"/> (the load rules report these).</exception>
    public static IReadOnlyList<QueryParamDef> BuildParams(string feature, string query, YMap? @params, IReadOnlyDictionary<string, EntityDef> entities)
    {
        var result = new List<QueryParamDef>();
        foreach (var (key, node) in @params?.Entries ?? [])
        {
            var name = key.Value;
            if (node is not YMap p) throw new InvalidOperationException($"Unvalidated parameter '{name}' of query '{query}': not a map");
            var type = OptionalText(p["type"]);
            var reference = OptionalText(p["ref"]);
            if ((type == null) == (reference == null))
                throw new InvalidOperationException($"Unvalidated parameter '{name}' of query '{query}': needs exactly one of type and ref");
            var label = new Label($"{feature}.queries.{query}.params.{name}", Naming.LabelText(name));
            FieldDef field;
            if (reference != null)
            {
                var qualified = Qualify(feature, reference);
                var target = entities.GetValueOrDefault(qualified)
                    ?? throw new InvalidOperationException($"Unvalidated parameter '{name}' of query '{query}': no entity '{qualified}'");
                field = new FieldDef(name, FieldType.Ref, Naming.ReferenceColumn(name), label, target: new ReferenceTarget(target.QualifiedName, target.Table, target.Schema, target.Id.Column, target.IsMapped, target.Id.KeyType));
            }
            else
            {
                var fieldType = type switch
                {
                    "string" => FieldType.String,
                    "int" => FieldType.Int,
                    "decimal" => FieldType.Decimal,
                    "bool" => FieldType.Bool,
                    "date" => FieldType.Date,
                    "datetime" => FieldType.DateTime,
                    _ => throw new InvalidOperationException($"Unvalidated parameter '{name}' of query '{query}': unknown type '{type}'"),
                };
                field = new FieldDef(name, fieldType, Naming.Column(name), label);
            }
            result.Add(new QueryParamDef(name, field, Bool(p["required"])));
        }
        return result;
    }
}
