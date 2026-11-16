using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The app schema's sql query keywords (add-sql-queries design D2): what the schema accepts and the errors
/// it gives for the rest. Models are written to a temporary folder and deleted again.</summary>
public class SqlQuerySchemaTests
{
    const string Report = """
          BrandSummary:
            sql: BrandSummary
            params: { minPrice: { type: decimal, required: true } }
            columns: { brand: string, products: int, averagePrice: { type: decimal, scale: 2 } }
            reads: [Product, Brand]
            unfiltered: true
        """;

    /// <summary>Loads a model whose catalogue feature has <paramref name="queries"/> (indented two spaces under
    /// <c>queries:</c>) and returns its diagnostics. The sql file for BrandSummary is always present.</summary>
    public static IReadOnlyList<Diagnostic> Load(string queries)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"karu-sqlschema-{Guid.NewGuid():N}");
        try
        {
            var source = Path.Combine(TestPaths.Fixtures, "sql-files-loaded");
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(dir, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            var app = Path.Combine(dir, "features", "catalogue", "catalogue.app.yaml");
            var text = File.ReadAllText(app);
            var start = text.IndexOf("queries:\n", StringComparison.Ordinal);
            var end = text.IndexOf("permissions:", StringComparison.Ordinal);
            File.WriteAllText(app, text[..start] + "queries:\n" + queries.TrimEnd() + "\n" + text[end..]);
            return ModelLoader.Load(dir).Diagnostics;
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    static Diagnostic SingleSchemaError(string queries)
    {
        var d = Assert.Single(Load(queries), x => x.Code.StartsWith("KARU2", StringComparison.Ordinal));
        Assert.Equal(Severity.Error, d.Severity);
        return d;
    }

    [Fact]
    public void Sample_report_shape_passes_the_schema()
    {
        // Other rules (the permission entry of a sql query) belong to later groups; the schema reports nothing.
        Assert.DoesNotContain(Load(Report), d => d.Code.StartsWith("KARU2", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_sql_key_is_accepted_together()
    {
        var queries = Report.Replace("    unfiltered: true", "    unfiltered: true\n    maxRows: 10000");
        Assert.DoesNotContain(Load(queries), d => d.Code.StartsWith("KARU2", StringComparison.Ordinal));
    }

    [Fact]
    public void Row_cap_out_of_range_is_an_error_at_the_value()
    {
        var d = SingleSchemaError(Report + "\n    maxRows: 50000");
        Assert.Contains("10000", d.Message);
        Assert.Equal(("features/catalogue/catalogue.app.yaml", 17, 14), (d.File, d.Line, d.Col));
    }

    [Fact]
    public void Row_cap_of_zero_is_an_error()
    {
        Assert.Contains("1", SingleSchemaError(Report + "\n    maxRows: 0").Message);
    }

    [Fact]
    public void Decimal_scale_above_ten_is_an_error()
    {
        var d = SingleSchemaError(Report.Replace("scale: 2", "scale: 12"));
        Assert.Contains("10", d.Message);
    }

    [Fact]
    public void Unknown_column_type_is_an_error()
    {
        SingleSchemaError(Report.Replace("products: int", "products: money"));
    }

    [Fact]
    public void Column_object_with_another_type_than_decimal_is_an_error()
    {
        SingleSchemaError(Report.Replace("products: int", "products: { type: int }"));
    }

    [Fact]
    public void Unfiltered_false_is_an_error()
    {
        SingleSchemaError(Report.Replace("unfiltered: true", "unfiltered: false"));
    }

    [Fact]
    public void Parameter_name_in_PascalCase_is_an_error()
    {
        SingleSchemaError(Report.Replace("minPrice: {", "MinPrice: {"));
    }

    [Fact]
    public void Column_name_in_PascalCase_is_an_error()
    {
        SingleSchemaError(Report.Replace("brand: string", "Brand: string"));
    }

    [Fact]
    public void Parameter_type_must_be_one_of_the_scalar_types()
    {
        SingleSchemaError(Report.Replace("type: decimal, required", "type: enum, required"));
    }

    [Fact]
    public void Sql_name_must_be_PascalCase_and_reads_must_not_repeat()
    {
        SingleSchemaError(Report.Replace("sql: BrandSummary", "sql: brandSummary"));
        SingleSchemaError(Report.Replace("reads: [Product, Brand]", "reads: [Product, Product]"));
        SingleSchemaError(Report.Replace("reads: [Product, Brand]", "reads: []"));
    }

    [Fact]
    public void Empty_params_and_columns_are_errors()
    {
        SingleSchemaError(Report.Replace("params: { minPrice: { type: decimal, required: true } }", "params: {}"));
        SingleSchemaError(Report.Replace("columns: { brand: string, products: int, averagePrice: { type: decimal, scale: 2 } }", "columns: {}"));
    }

    [Fact]
    public void Unknown_query_key_lists_the_ten_allowed_keys()
    {
        var d = Assert.Single(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "query-params")).Diagnostics);
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Contains("unknown key 'limit'", d.Message);
        Assert.Contains("Allowed keys: from, select, where, orderBy, params, sql, columns, reads, unfiltered, maxRows", d.Message);
    }

    [Fact]
    public void Params_are_legal_on_a_yaml_query()
    {
        var queries = "  CheapProducts:\n    from: Product\n    select: [name]\n    params: { minPrice: { type: decimal } }\n" + Report;
        Assert.DoesNotContain(Load(queries), d => d.Code.StartsWith("KARU2", StringComparison.Ordinal));
    }
}
