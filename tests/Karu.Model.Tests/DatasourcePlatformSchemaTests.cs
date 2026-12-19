using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The platformSchema setting of infra/datasources.yaml (add-platform-schema group 1): KARU725 and KARU726, the
/// allowed-keys list, the metamodel field, and that a model without the setting is unchanged. Each
/// datasource-platform-schema-* fixture's expected.txt pins the exact diagnostics (ModelLoaderTests).</summary>
public class DatasourcePlatformSchemaTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    [Fact]
    public void Schema_declared_loads_cleanly_and_reaches_the_data_source()
    {
        var result = MetamodelBuilder.Build(Fixture("datasource-platform-schema-declared"));
        Assert.Empty(result.Diagnostics);
        Assert.Equal(
            [new DataSourceDef("default", "sqlite", "data/backoffice.db"),
             new DataSourceDef("postgres", "postgresql", null, "KARU_POSTGRES_CONNECTION", "karu")],
            result.Model!.DataSources);
        Assert.Equal("karu", result.Model.DataSources[1].PlatformSchema);
        Assert.Null(result.Model.DataSources[0].PlatformSchema);
    }

    [Fact]
    public void Refused_on_sqlite_with_KARU725_at_the_key()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("datasource-platform-schema-sqlite")).Diagnostics);
        Assert.Equal((Codes.PlatformSchema, Severity.Error, "infra/datasources.yaml", 1, 48), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.Equal("KARU725", d.Code);
        Assert.Contains("a sqlite data source keeps the platform tables in the database file", d.Message);
    }

    [Fact]
    public void Reserved_prefix_is_KARU725_at_the_name()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("datasource-platform-schema-reserved")).Diagnostics);
        Assert.Equal((Codes.PlatformSchema, Severity.Error, "infra/datasources.yaml", 2, 91), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.Contains("'pg_karu' starts with 'pg_'", d.Message);
    }

    [Fact]
    public void A_name_outside_the_pattern_is_a_schema_error()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("datasource-platform-schema-bad-name")).Diagnostics);
        Assert.Equal((Codes.BadPattern, Severity.Error, 2), (d.Code, d.Severity, d.Line));
    }

    [Fact]
    public void Mapped_model_without_a_platform_schema_warns_KARU726_at_the_data_source()
    {
        var loaded = ModelLoader.Load(Fixture("datasource-platform-schema-mapped-missing"));
        var d = Assert.Single(loaded.Diagnostics);
        Assert.Equal((Codes.PlatformSchemaMissing, Severity.Warning, "infra/datasources.yaml", 2, 1), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.Equal("KARU726", d.Code);
        Assert.Equal("platform tables will be created in the connection's current schema, next to the mapped tables; " +
            "set platformSchema, e.g. platformSchema: karu", d.Message);
        Assert.False(loaded.HasErrors);
    }

    [Fact]
    public void Mapped_model_on_sqlserver_without_a_platform_schema_warns_KARU726_at_the_data_source_and_exits_clean()
    {
        var loaded = ModelLoader.Load(Fixture("sqlserver-mapped-entity"));
        var d = Assert.Single(loaded.Diagnostics);
        Assert.Equal((Codes.PlatformSchemaMissing, Severity.Warning, "infra/datasources.yaml", 3, 1), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.Equal("platform tables will be created in the connection's current schema, next to the mapped tables; " +
            "set platformSchema, e.g. platformSchema: karu", d.Message);
        Assert.False(loaded.HasErrors);
    }

    [Fact]
    public void Mapped_model_with_a_platform_schema_has_no_diagnostics()
    {
        Assert.Empty(ModelLoader.Load(Fixture("datasource-platform-schema-mapped-set")).Diagnostics);
        Assert.Equal("karu", MetamodelBuilder.Build(Fixture("datasource-platform-schema-mapped-set")).Model!.DataSource.PlatformSchema);
    }

    [Fact]
    public void A_model_without_mapped_entities_gets_no_KARU726()
    {
        // datasource-sqlite-and-postgresql declares a postgresql data source and no storage file.
        Assert.Empty(ModelLoader.Load(Fixture("datasource-sqlite-and-postgresql")).Diagnostics);
    }

    [Fact]
    public void Unknown_key_message_lists_readOnlyConnectionEnv_last()
    {
        var message = Assert.Single(ModelLoader.Load(Fixture("datasource-connection-in-yaml")).Diagnostics).Message;
        Assert.EndsWith("Allowed keys: dialect, file, connectionEnv, platformSchema, readOnlyConnectionEnv", message);
    }

    [Fact]
    public void Sample_legacy_orders_sets_a_platform_schema_and_reports_nothing()
    {
        var sample = Path.GetFullPath(Path.Combine(TestPaths.Schemas, "..", "samples", "legacy-orders"));
        var result = MetamodelBuilder.Build(sample);
        Assert.Empty(result.Diagnostics);
        Assert.Equal("karu_platform", result.Model!.DataSources.Single(s => s.Name == "postgres").PlatformSchema);
    }

    [Fact]
    public void Backoffice_loads_without_a_new_diagnostic_and_with_no_platform_schema()
    {
        // DataSourceDef is not serialized into any metamodel, snapshot or product-metadata JSON (none of them contains
        // "connectionEnv"), so the new member cannot change those files; the Cli and Ui golden tests confirm that.
        var sample = Path.GetFullPath(Path.Combine(TestPaths.Schemas, "..", "samples", "backoffice"));
        var result = MetamodelBuilder.Build(sample);
        Assert.Empty(result.Diagnostics);
        Assert.All(result.Model!.DataSources, s => Assert.Null(s.PlatformSchema));
    }
}
