using Karu.Metamodel;

namespace Karu.Model.Tests;

/// <summary>Task 5.3 (add-sql-queries design D8, metamodel spec): the metamodel built from the sql-query-report fixture.</summary>
public class SqlQueryBuilderTests
{
    static AppModel Model() => ExtFixture.Build("sql-query-report");

    [Fact]
    public void Sample_report_is_in_the_metamodel()
    {
        var q = Model().FindSqlQuery("catalogue", "BrandSummary")!;
        Assert.Equal("Catalogue.BrandSummary", q.QualifiedName);
        Assert.Equal("BrandSummary", q.File);
        Assert.Equal(["brand", "products", "averagePrice"], q.Columns.Select(c => c.Name));
        Assert.Equal([FieldType.String, FieldType.Int, FieldType.Decimal], q.Columns.Select(c => c.Field.Type));
        Assert.Equal(["Catalogue.Product", "Catalogue.Brand"], q.Reads);
        Assert.False(q.Unfiltered);
        Assert.Equal(1000, q.MaxRows);
        Assert.Equal(["Manager"], q.Roles);
        var p = Assert.Single(q.Params);
        Assert.Equal(("minPrice", true, FieldType.Decimal), (p.Name, p.Required, p.Field.Type));
    }

    [Fact]
    public void Both_dialect_texts_are_kept_by_dialect_name()
    {
        var q = Model().FindSqlQuery("catalogue", "BrandSummary")!;
        Assert.Equal(["postgresql", "sqlite"], q.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("features/catalogue/BrandSummary.sqlite.sql", q.Files["sqlite"].Path);
        Assert.Equal("features/catalogue/BrandSummary.postgresql.sql", q.Files["postgresql"].Path);
        Assert.StartsWith("select b.name as brand", q.Files["sqlite"].Text);
        Assert.Contains("p.price >= @minPrice", q.Files["postgresql"].Text);
    }

    [Fact]
    public void A_column_field_carries_name_type_scale_column_and_label()
    {
        var q = Model().FindSqlQuery("catalogue", "BrandSummary")!;
        var average = q.Columns[2].Field;
        Assert.Equal(("averagePrice", FieldType.Decimal, 2, "average_price"), (average.Name, average.Type, average.Scale, average.Column));
        Assert.Equal("catalogue.queries.BrandSummary.columns.averagePrice", average.Label.Key);
        Assert.Equal("Average price", average.Label.Text);
        Assert.Equal("catalogue.queries.BrandSummary.columns.brand", q.Columns[0].Field.Label.Key);
        Assert.Equal("Brand", q.Columns[0].Field.Label.Text);
    }

    [Fact]
    public void A_decimal_column_without_a_scale_gets_scale_2_and_an_explicit_scale_is_kept()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-sqlbuild-" + Guid.NewGuid().ToString("N"));
        try
        {
            Copy(ExtFixture.Dir("sql-query-report"), dir);
            var feature = Path.Combine(dir, "features", "catalogue");
            var app = Path.Combine(feature, "catalogue.app.yaml");
            File.WriteAllText(app, File.ReadAllText(app).Replace("columns: { brands: int }",
                "columns: { brands: int, ratio: decimal, share: { type: decimal, scale: 4 } }"));
            const string Sql = "select count(b.id) as brands, 1 as ratio, 1 as share from catalogue_brand b where b.deleted_at is null\n";
            File.WriteAllText(Path.Combine(feature, "BrandCount.sqlite.sql"), Sql);
            File.WriteAllText(Path.Combine(feature, "BrandCount.postgresql.sql"), Sql);
            var build = MetamodelBuilder.Build(dir);
            Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
            var q = build.Model!.FindSqlQuery("catalogue", "BrandCount")!;
            Assert.Equal([2, 4], q.Columns.Skip(1).Select(c => c.Field.Scale));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }

    [Fact]
    public void Max_rows_is_the_default_1000_or_the_declared_value()
    {
        var model = Model();
        Assert.Equal(1000, model.FindSqlQuery("catalogue", "BrandSummary")!.MaxRows);
        Assert.Equal(50, model.FindSqlQuery("catalogue", "BrandCount")!.MaxRows);
    }

    [Fact]
    public void A_single_read_without_params_is_built()
    {
        var q = Model().FindSqlQuery("catalogue", "BrandCount")!;
        Assert.Equal(["Catalogue.Brand"], q.Reads);
        Assert.Empty(q.Params);
        Assert.False(q.Unfiltered);
    }

    [Fact]
    public void FindQuery_does_not_return_a_sql_query_and_the_yaml_query_is_built_as_before()
    {
        var model = Model();
        Assert.Null(model.FindQuery("catalogue", "BrandSummary"));
        Assert.Null(model.FindQuery("catalogue", "BrandCount"));
        Assert.NotNull(model.FindQuery("catalogue", "AllProducts"));
        Assert.Equal(["AllProducts"], model.Queries.Select(q => q.Name));
        Assert.Equal(["BrandSummary", "BrandCount"], model.SqlQueries.Select(q => q.Name));
    }

    [Fact]
    public void An_unfiltered_query_reading_a_filtered_entity_is_built_with_unfiltered_true()
    {
        var build = MetamodelBuilder.Build(ExtFixture.Dir("sql-query-filtered-ok"));
        Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
        Assert.True(build.Model!.FindSqlQuery("catalogue", "BrandSummary")!.Unfiltered);
    }
}
