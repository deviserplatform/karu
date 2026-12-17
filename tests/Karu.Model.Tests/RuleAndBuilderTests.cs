using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

public class RuleAndBuilderTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    // Group 4 rules: each fixture is covered by the generic expected.txt test (exact location, no other codes);
    // this test pins the code each fixture must produce, so a rule cannot silently move to another code.
    [Theory]
    [InlineData("rule-scale-on-int", Codes.DecimalOnly)]
    [InlineData("rule-precision-on-string", Codes.DecimalOnly)]
    [InlineData("rule-enum-without-values", Codes.EnumNeedsValues)]
    [InlineData("rule-scale-exceeds-precision", Codes.ScaleExceedsPrecision)]
    [InlineData("rule-field-named-id", Codes.ReservedFieldId)]
    [InlineData("rule-field-pascal-case", Codes.NameCasing)]
    [InlineData("rule-entity-camel-case", Codes.NameCasing)]
    [InlineData("rule-enum-value-casing", Codes.NameCasing)]
    [InlineData("rule-feature-uppercase", Codes.NameCasing)]
    [InlineData("rule-duplicate-entity", Codes.DuplicateKey)]
    [InlineData("rule-table-collision", Codes.StorageCollision)]
    [InlineData("rule-reserved-table-prefix", Codes.ReservedTable)]
    [InlineData("rule-dialect-not-sqlite", Codes.UnsupportedDialect)]
    [InlineData("rule-precision-above-dialect", Codes.PrecisionAboveDialect)]
    [InlineData("datasource-connection-in-yaml", Codes.UnknownKey)]
    [InlineData("datasource-other-dialect-keys", Codes.KeyOfOtherDialect)]
    [InlineData("datasource-postgresql-file", Codes.KeyOfOtherDialect)]
    [InlineData("datasource-no-default", Codes.DefaultDatasourceMissing)]
    [InlineData("datasource-sqlite-without-file", Codes.MissingRequired)]
    [InlineData("precision-strictest-dialect-wins", Codes.PrecisionAboveDialect)]
    public void Rule_fixture_yields_exactly_one_error_with_its_code(string fixture, string code)
    {
        var d = Assert.Single(ModelLoader.Load(Fixture(fixture)).Diagnostics);
        Assert.Equal(code, d.Code);
        Assert.Equal(Severity.Error, d.Severity);
    }

    [Fact]
    public void Messages_say_what_to_change()
    {
        string Msg(string f) => Assert.Single(ModelLoader.Load(Fixture(f)).Diagnostics).Message;
        Assert.Contains("decimal fields only", Msg("rule-scale-on-int"));
        Assert.Contains("needs 'values'", Msg("rule-enum-without-values"));
        Assert.Contains("platform provides the id field", Msg("rule-field-named-id"));
        Assert.Contains("camelCase", Msg("rule-field-pascal-case"));
        Assert.Contains("'karu_' table prefix is reserved", Msg("rule-reserved-table-prefix"));
        Assert.Contains("'oracle' is not supported; the supported dialects are sqlite, postgresql, sqlserver", Msg("rule-dialect-not-sqlite"));
        Assert.Contains("up to 15", Msg("rule-precision-above-dialect"));
    }

    [Fact]
    public void Dialect_limit_comes_from_the_caller()
    {
        var strict = new DialectLimits("sqlite", 10);
        var diags = ModelLoader.Load(Fixture("valid"), strict).Diagnostics;
        var d = Assert.Single(diags);
        Assert.Equal(Codes.PrecisionAboveDialect, d.Code);
        Assert.Empty(ModelLoader.Load(Fixture("rule-precision-above-dialect"), new DialectLimits("sqlite", 28)).Diagnostics);
    }

    [Fact]
    public void Datasource_messages_say_what_to_change()
    {
        string Msg(string f) => Assert.Single(ModelLoader.Load(Fixture(f)).Diagnostics).Message;
        var connection = Msg("datasource-connection-in-yaml");
        Assert.Contains("unknown key 'connection'", connection);
        Assert.Contains("dialect", connection);
        Assert.Contains("connectionEnv", connection);
        Assert.Contains("a sqlite data source takes 'file'", Msg("datasource-other-dialect-keys"));
        Assert.Contains("a postgresql data source takes 'connectionEnv'", Msg("datasource-postgresql-file"));
        Assert.Contains("the data source 'default' is required", Msg("datasource-no-default"));
        Assert.Contains("a sqlite data source needs 'file'", Msg("datasource-sqlite-without-file"));
    }

    [Fact]
    public void Sqlite_and_postgresql_declared_load_cleanly_and_build_both_in_order()
    {
        var result = MetamodelBuilder.Build(Fixture("datasource-sqlite-and-postgresql"));
        Assert.Empty(result.Diagnostics);
        var model = result.Model!;
        Assert.Equal(
            [new DataSourceDef("default", "sqlite", "data/backoffice.db"),
             new DataSourceDef("postgres", "postgresql", null, "KARU_POSTGRES_CONNECTION")],
            model.DataSources);
        Assert.Same(model.DataSources[0], model.DataSource);
    }

    [Fact]
    public void Single_data_source_model_lists_just_default()
    {
        var model = MetamodelBuilder.Build(Fixture("valid")).Model!;
        Assert.Equal([model.DataSource], model.DataSources);
    }

    [Fact]
    public void Precision_is_checked_against_every_declared_dialect()
    {
        // Decimal precision too high for SQLite.
        var sqlite = Assert.Single(ModelLoader.Load(Fixture("rule-precision-above-dialect")).Diagnostics);
        Assert.Equal((5, 42), (sqlite.Line, sqlite.Col));
        Assert.StartsWith("sqlite supports decimal precision up to 15", sqlite.Message);
        // Precision allowed on PostgreSQL only.
        Assert.Empty(ModelLoader.Load(Fixture("precision-postgresql-only")).Diagnostics);
        Assert.NotNull(MetamodelBuilder.Build(Fixture("precision-postgresql-only")).Model);
        // Strictest declared dialect wins, reported once.
        var both = Assert.Single(ModelLoader.Load(Fixture("precision-strictest-dialect-wins")).Diagnostics);
        Assert.StartsWith("sqlite supports decimal precision up to 15", both.Message);
        // Explicit list overload: only known dialects that are declared count.
        Assert.Empty(ModelLoader.Load(Fixture("precision-strictest-dialect-wins"), [DialectLimits.PostgreSql]).Diagnostics);
        Assert.Single(MetamodelBuilder.Build(Fixture("precision-strictest-dialect-wins"), DialectLimits.Known).Diagnostics);
    }

    [Fact]
    public void Postgresql_limit_is_28_digits()
    {
        Assert.Equal(new DialectLimits("postgresql", 28), DialectLimits.PostgreSql);
        Assert.Equal([DialectLimits.Sqlite, DialectLimits.PostgreSql, DialectLimits.SqlServer], DialectLimits.Known);
    }

    [Fact]
    public void Model_with_one_error_yields_diagnostics_and_no_metamodel()
    {
        var result = MetamodelBuilder.Build(Fixture("rule-scale-on-int"));
        Assert.Null(result.Model);
        Assert.True(result.HasErrors);
        Assert.Single(result.Diagnostics);
    }

    [Fact]
    public void Warnings_do_not_block_the_metamodel()
    {
        var result = MetamodelBuilder.Build(Fixture("unlisted-feature-folder"));
        Assert.NotNull(result.Model);
        Assert.Single(result.Diagnostics);
    }

    [Fact]
    public void Defaults_are_filled_in()
    {
        var result = MetamodelBuilder.Build(Fixture("valid"));
        var product = result.Model!.FindEntity("Catalogue.Product")!;
        var sku = product.Field("sku")!;
        Assert.True(sku.Required);
        Assert.True(sku.Unique);
        Assert.Equal(32m, sku.Max);
        Assert.Null(sku.Min);
        Assert.Equal(12, product.Field("price")!.Precision);
        Assert.Equal(2, product.Field("price")!.Scale);
    }

    [Fact]
    public void Unset_flags_default_to_false_and_decimal_to_15_2()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"defaults-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "features", "catalogue"));
        Directory.CreateDirectory(Path.Combine(dir, "infra"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "app.yaml"), "schemaVersion: 1\nname: a\nfeatures: [catalogue]\n");
            File.WriteAllText(Path.Combine(dir, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: a.db }\n");
            File.WriteAllText(Path.Combine(dir, "features", "catalogue", "catalogue.app.yaml"),
                "entities:\n  Item:\n    fields:\n      cost: { type: decimal }\n");
            var model = MetamodelBuilder.Build(dir).Model!;
            Assert.Equal("a", model.Label);
            var cost = model.FindEntity("Catalogue.Item")!.Field("cost")!;
            Assert.False(cost.Required);
            Assert.False(cost.Unique);
            Assert.Equal((15, 2), (cost.Precision, cost.Scale));
        }
        finally { Directory.Delete(dir, true); }
    }
}
