using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary><c>.sql</c> files of a feature folder at load (add-sql-queries design D5) and the metamodel built from a
/// model that declares sql queries.</summary>
public class SqlFileLoadingTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    [Fact]
    public void A_sql_file_keeps_its_text_and_relative_path_and_gives_no_KARU604()
    {
        var loaded = ModelLoader.Load(Fixture("sql-files-loaded"));
        var feature = Assert.Single(loaded.Features);
        var file = Assert.Single(feature.SqlFiles);
        Assert.Equal("BrandSummary.sqlite.sql", file.Key);
        Assert.Equal("features/catalogue/BrandSummary.sqlite.sql", file.Value.Path);
        Assert.Equal(File.ReadAllText(Path.Combine(Fixture("sql-files-loaded"), "features", "catalogue", "BrandSummary.sqlite.sql")), file.Value.Text);
        Assert.StartsWith("select b.name as brand", file.Value.Text);
        Assert.DoesNotContain(loaded.Diagnostics, d => d.Code == Codes.StrayFile);
    }

    [Fact]
    public void Another_stray_file_still_gives_todays_KARU604()
    {
        var loaded = ModelLoader.Load(Fixture("sql-files-stray"));
        var d = Assert.Single(loaded.Diagnostics, x => x.Code == Codes.StrayFile);
        Assert.Equal((Severity.Warning, "features/catalogue/notes.txt"), (d.Severity, d.File));
        Assert.Equal("'notes.txt' is ignored: a feature folder holds catalogue.app.yaml and catalogue.ui.yaml only", d.Message);
        Assert.Single(Assert.Single(loaded.Features).SqlFiles);
    }

    [Fact]
    public void Line_ends_are_normalised_to_LF_and_names_that_do_not_match_stay_stray()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"karu-sqlfiles-{Guid.NewGuid():N}");
        try
        {
            CopyDirectory(Fixture("sql-files-loaded"), dir);
            var feature = Path.Combine(dir, "features", "catalogue");
            File.WriteAllBytes(Path.Combine(feature, "BrandSummary.postgresql.sql"), "select 1\r\nfrom t\r\n"u8.ToArray());
            File.AppendAllText(Path.Combine(dir, "infra", "datasources.yaml"), "postgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }\n");   // so the postgresql file is not an unknown dialect (KARU604)
            File.WriteAllText(Path.Combine(feature, "lower.sqlite.sql"), "select 1");
            File.WriteAllText(Path.Combine(feature, "Report.sql"), "select 1");
            var loaded = ModelLoader.Load(dir);
            var files = Assert.Single(loaded.Features).SqlFiles;
            Assert.Equal(["BrandSummary.postgresql.sql", "BrandSummary.sqlite.sql"], files.Keys.Order(StringComparer.Ordinal));
            Assert.Equal("select 1\nfrom t\n", files["BrandSummary.postgresql.sql"].Text);
            Assert.Equal(["Report.sql", "lower.sqlite.sql"],
                loaded.Diagnostics.Where(d => d.Code == Codes.StrayFile).Select(d => Path.GetFileName(d.File)).Order(StringComparer.Ordinal));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_valid_fixture_builds_with_no_sql_queries_and_no_params()
    {
        var result = MetamodelBuilder.Build(Fixture("valid"));
        Assert.NotNull(result.Model);
        Assert.Empty(result.Model!.SqlQueries);
        Assert.All(result.Model.Queries, q => Assert.Empty(q.Params));
        Assert.Null(result.Model.FindSqlQuery("catalogue", "AllProducts"));
    }

    static IReadOnlyDictionary<string, EntityDef> Entities() =>
        new Dictionary<string, EntityDef>
        {
            ["Catalogue.Brand"] = new("catalogue", "Brand",
                [new FieldDef("name", FieldType.String, "name", Label.ForField("catalogue", "Brand", "name"))]),
        };

    static YMap Params(string yaml) => (YMap)YamlTreeLoader.LoadText(yaml, "p.yaml", []).Root!;

    [Fact]
    public void BuildParams_makes_synthetic_fields_with_labels_and_targets()
    {
        var built = MetamodelBuilder.BuildParams("catalogue", "AllProducts", Params("""
            maxPrice: { type: decimal }
            brand: { ref: Brand, required: true }
            since: { type: datetime }
            """), Entities());
        Assert.Equal(["maxPrice", "brand", "since"], built.Select(p => p.Name));
        var price = built[0];
        Assert.False(price.Required);
        Assert.Equal(FieldType.Decimal, price.Field.Type);
        Assert.Equal("max_price", price.Field.Column);
        Assert.Equal("catalogue.queries.AllProducts.params.maxPrice", price.Field.Label.Key);
        Assert.Equal("Max price", price.Field.Label.Text);
        var brand = built[1];
        Assert.True(brand.Required);
        Assert.Equal(FieldType.Ref, brand.Field.Type);
        Assert.Equal(new ReferenceTarget("Catalogue.Brand", "catalogue_brand"), brand.Field.Target);
        Assert.Equal("brand_id", brand.Field.Column);
        Assert.Equal(FieldType.DateTime, built[2].Field.Type);
        Assert.Empty(MetamodelBuilder.BuildParams("catalogue", "AllProducts", null, Entities()));
    }

    [Theory]
    [InlineData("a: { ref: Nothing }")]
    [InlineData("a: { type: decimal, ref: Brand }")]
    [InlineData("a: { required: true }")]
    [InlineData("a: { type: enum }")]
    [InlineData("a: decimal")]
    public void BuildParams_throws_InvalidOperationException_on_input_the_load_rules_refuse(string text)
    {
        var e = Assert.Throws<InvalidOperationException>(() => MetamodelBuilder.BuildParams("catalogue", "AllProducts", Params(text), Entities()));
        Assert.Contains("Unvalidated parameter 'a' of query 'AllProducts'", e.Message);
    }

    static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
    }
}
