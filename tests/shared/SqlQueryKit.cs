using Karu.Data.Query.SqlQueries;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>Code-built sql queries for the sql-query tests of each provider project (add-sql-queries group 7).</summary>
internal static class SqlQueryKit
{
    public static FieldDef Synthetic(string name, FieldType type, int scale = 2) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "BrandSummary", name), precision: 12, scale: scale);

    public static SqlColumnDef Column(string name, FieldType type, int scale = 2) => new(name, Synthetic(name, type, scale));

    public static QueryParamDef Param(string name, FieldType type, bool required = false) =>
        new(name, Synthetic(name, type), required);

    public static SqlQueryDef Query(string sql, IReadOnlyList<SqlColumnDef> columns, IReadOnlyList<QueryParamDef>? @params = null,
        int maxRows = 1000, string name = "Report", string dialect = Dialect.Name) =>
        new(name, "catalogue", name, @params ?? [], columns, ["Brand"], false, maxRows, ["Manager"],
            new Dictionary<string, SqlFileDef>
            {
                [dialect] = new($"features/catalogue/{name}.{dialect}.sql", sql),
            });

    public static AppModel Model(params SqlQueryDef[] queries) =>
        new("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [], []) { SqlQueries = queries }],
            Dialect.SqlDataSource());

    public static Dictionary<string, object> Values(params (string Name, object Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value);
}
