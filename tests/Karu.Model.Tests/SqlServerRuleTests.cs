using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The sqlserver data source (add-sqlserver-provider group 4, design D4 and D5): the dialect shape, platformSchema,
/// the size limits KARU728 and decimal KARU703, and KARU726 on a mapped model. The sqlserver-*
/// fixtures' expected.txt pin the exact diagnostics (ModelLoaderTests); these tests pin codes, places and messages.</summary>
public class SqlServerRuleTests
{
    const string SqliteAndSqlServer =
        "default: { dialect: sqlite, file: data/shop.db }\nsql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION }\n";

    const string OnlySqlServer = "default: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION }\n";

    const string SqliteAndPostgres =
        "default: { dialect: sqlite, file: data/shop.db }\npostgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }\n";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    static List<Diagnostic> Load(string app, string datasources) =>
        EntityIdTests.WithFolder(app, null, root => ModelLoader.Load(root).Diagnostics, datasources: datasources);

    static Diagnostic Single(string app, string datasources, string code) =>
        Assert.Single(Load(app, datasources), d => d.Code == code);

    static string Datasources(string platformSchema) =>
        $"default: {{ dialect: sqlite, file: data/shop.db }}\nsql: {{ dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, platformSchema: {platformSchema} }}\n";

    // ---- 4.1 the data source shape and platformSchema ----

    [Fact]
    public void An_unknown_dialect_names_the_three_supported_ones()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("rule-dialect-not-sqlite")).Diagnostics);
        Assert.Equal((Codes.UnsupportedDialect, "infra/datasources.yaml", 1, 21), (d.Code, d.File, d.Line, d.Col));
        Assert.Equal("dialect 'oracle' is not supported; the supported dialects are sqlite, postgresql, sqlserver", d.Message);
    }

    [Fact]
    public void SQL_Server_declared_loads_clean_with_the_sqlserver_dialect()
    {
        Assert.Empty(ModelLoader.Load(Fixture("sqlserver-declared")).Diagnostics);
        var result = MetamodelBuilder.Build(Fixture("sqlserver-declared"));
        Assert.Empty(result.Diagnostics);
        Assert.Equal(
            [new DataSourceDef("default", "sqlite", "data/backoffice.db"),
             new DataSourceDef("sql", "sqlserver", null, "KARU_SQLSERVER_CONNECTION")],
            result.Model!.DataSources);
    }

    [Fact]
    public void SQL_Server_takes_connectionEnv_not_file()
    {
        var d = Single("entities: {}\n", "default: { dialect: sqlserver, file: data/app.db }\n", Codes.KeyOfOtherDialect);
        Assert.Contains("a sqlserver data source takes 'connectionEnv'", d.Message);
        Assert.Contains("connectionEnv: KARU_SQLSERVER_CONNECTION", d.Message);
    }

    [Fact]
    public void A_platform_schema_on_SQL_Server_loads_and_reaches_the_data_source()
    {
        Assert.Empty(ModelLoader.Load(Fixture("sqlserver-platform-schema-declared")).Diagnostics);
        var result = MetamodelBuilder.Build(Fixture("sqlserver-platform-schema-declared"));
        Assert.Empty(result.Diagnostics);
        Assert.Equal("karu", result.Model!.DataSources.Single(s => s.Name == "sql").PlatformSchema);
    }

    [Fact]
    public void A_reserved_platform_schema_is_KARU725_at_the_name()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("sqlserver-platform-schema-reserved")).Diagnostics);
        Assert.Equal((Codes.PlatformSchema, Severity.Error, "infra/datasources.yaml", 2), (d.Code, d.Severity, d.File, d.Line));
        Assert.Equal("platformSchema 'db_owner' is reserved by SQL Server (sys, guest, information_schema and names starting with 'db_'); choose another name, e.g. karu", d.Message);
    }

    [Theory]
    [InlineData("db_owner")]
    [InlineData("sys")]
    [InlineData("guest")]
    [InlineData("information_schema")]
    [InlineData("db_datareader")]
    public void Every_reserved_name_is_refused_on_SQL_Server(string name)
    {
        var d = Single("entities: {}\n", Datasources(name), Codes.PlatformSchema);
        Assert.Equal((Severity.Error, 2), (d.Severity, d.Line));
        Assert.Contains($"platformSchema '{name}' is reserved by SQL Server", d.Message);
    }

    [Theory]
    [InlineData("karu")]
    [InlineData("pg_karu")]   // PostgreSQL's reserved prefix means nothing on SQL Server
    [InlineData("sysx")]
    [InlineData("dbo_x")]
    public void Other_names_are_allowed_on_SQL_Server(string name) =>
        Assert.Empty(Load("entities: {}\n", Datasources(name)));

    [Fact]
    public void SQL_Server_names_are_allowed_on_postgresql()
    {
        var ds = "default: { dialect: sqlite, file: data/shop.db }\npostgres: { dialect: postgresql, connectionEnv: KARU_DB, platformSchema: sys }\n";
        Assert.Empty(Load("entities: {}\n", ds));
    }

    [Fact]
    public void A_platform_schema_name_over_63_bytes_is_a_schema_error_on_SQL_Server_too()
    {
        var d = Assert.Single(Load("entities: {}\n", Datasources(new string('a', 64))));
        Assert.Equal(Severity.Error, d.Severity);
        Assert.NotEqual(Codes.PlatformSchema, d.Code);
    }

    // ---- 4.2 KARU728 and KARU703: one test per row of design D5 ----

    static string Product(string field) => $"entities:\n  Product:\n    fields:\n      {field}\n";

    [Fact]
    public void A_unique_string_of_851_is_KARU728_at_the_field()
    {
        var d = Single(Product("email: { type: string, max: 851, unique: true }"), SqliteAndSqlServer, Codes.KeySizeAboveDialect);
        Assert.Equal((Severity.Error, "features/shop/shop.app.yaml", 4, 7), (d.Severity, d.File, d.Line, d.Col));
        Assert.Equal("unique string 'email' needs max 850 or less on sqlserver (an index key holds at most 1,700 bytes)", d.Message);
    }

    [Fact]
    public void A_unique_string_without_max_is_KARU728()
    {
        var d = Single(Product("email: { type: string, unique: true }"), SqliteAndSqlServer, Codes.KeySizeAboveDialect);
        Assert.Equal("unique string 'email' needs max 850 or less on sqlserver (an index key holds at most 1,700 bytes)", d.Message);
    }

    [Fact]
    public void A_unique_string_of_850_and_a_non_unique_long_string_load_clean()
    {
        Assert.Empty(Load("entities:\n  Product:\n    fields:\n      email: { type: string, max: 850, unique: true }\n      notes: { type: string, max: 4000 }\n      memo: { type: string }\n",
            SqliteAndSqlServer));
    }

    [Fact]
    public void A_unique_enum_is_KARU728_at_the_field()
    {
        var d = Single(Product("kind: { type: enum, values: [A, B], unique: true }"), SqliteAndSqlServer, Codes.KeySizeAboveDialect);
        Assert.Equal((Severity.Error, 4, 7), (d.Severity, d.Line, d.Col));
        Assert.Equal("'kind' is a unique enum; sqlserver cannot index an nvarchar(max) column. Use a string field with max 850 or less", d.Message);
    }

    [Fact]
    public void A_string_id_of_451_is_KARU728_at_the_max()
    {
        var d = Single("entities:\n  Product:\n    id: { type: string, assigned: true, max: 451 }\n    fields:\n      name: { type: string, max: 20 }\n",
            SqliteAndSqlServer, Codes.KeySizeAboveDialect);
        Assert.Equal((Severity.Error, 3, 41), (d.Severity, d.Line, d.Col));
        Assert.Equal("a string id needs max 450 or less on sqlserver (a primary key holds at most 900 bytes)", d.Message);
    }

    [Fact]
    public void A_string_id_of_450_loads_clean()
    {
        Assert.Empty(Load("entities:\n  Product:\n    id: { type: string, assigned: true, max: 450 }\n    fields:\n      name: { type: string, max: 20 }\n",
            SqliteAndSqlServer));
    }

    const string TwoPartKey = """
        entities:
          Parcel:
            key: [code, region]
            fields:
              code: { type: string, max: 400, required: true }
              region: { type: string, max: {0}, required: true }
        """;

    [Fact]
    public void A_composite_key_of_1000_bytes_is_KARU728_at_the_key()
    {
        var d = Single(TwoPartKey.Replace("{0}", "100") + "\n", SqliteAndSqlServer, Codes.KeySizeAboveDialect);
        Assert.Equal((Severity.Error, 3, 5), (d.Severity, d.Line, d.Col));
        Assert.Equal("the key of 'Parcel' needs 1000 bytes; sqlserver primary keys hold at most 900", d.Message);
    }

    [Fact]
    public void A_composite_key_of_900_bytes_loads_clean()
    {
        Assert.Empty(Load(TwoPartKey.Replace("{0}", "50") + "\n", SqliteAndSqlServer));
    }

    [Fact]
    public void Composite_key_parts_count_int_4_uuid_16_and_the_target_key_for_a_reference()
    {
        // 4 (int) + 16 (uuid reference) + 8 (integer reference) + 2 * 436 (string) = 900
        const string app = """
            entities:
              Shipper:
                id: uuid
                fields:
                  name: { type: string, max: 40 }
              Shop:
                fields:
                  name: { type: string, max: 40 }
              Parcel:
                key: [shipper, shop, number, code]
                fields:
                  shipper: { ref: Shipper, required: true }
                  shop: { ref: Shop, required: true }
                  number: { type: int, required: true }
                  code: { type: string, max: {0}, required: true }
            """;
        Assert.Empty(Load(app.Replace("{0}", "436") + "\n", SqliteAndSqlServer));
        var d = Single(app.Replace("{0}", "437") + "\n", SqliteAndSqlServer, Codes.KeySizeAboveDialect);
        Assert.Contains("needs 902 bytes", d.Message);
    }

    [Fact]
    public void A_reference_part_to_a_string_id_counts_the_target_max()
    {
        const string app = """
            entities:
              Country:
                id: { type: string, assigned: true, max: 400 }
                fields:
                  name: { type: string, max: 40 }
              Region:
                key: [country, code]
                fields:
                  country: { ref: Country, required: true }
                  code: { type: string, max: 51, required: true }
            """;
        var d = Single(app + "\n", SqliteAndSqlServer, Codes.KeySizeAboveDialect);
        Assert.Equal("the key of 'Region' needs 902 bytes; sqlserver primary keys hold at most 900", d.Message);
    }

    [Fact]
    public void Decimal_precision_30_is_KARU703_at_the_value_on_sqlserver()
    {
        // The schema's own 1-to-28 range (KARU206) reports the same value for every dialect; KARU703 adds the dialect.
        var d = Single(Product("price: { type: decimal, precision: 30 }"), OnlySqlServer, Codes.PrecisionAboveDialect);
        Assert.Equal((Severity.Error, 4, 42), (d.Severity, d.Line, d.Col));
        Assert.Contains("sqlserver supports decimal precision up to 28, but 'price' asks for 30", d.Message);
    }

    [Fact]
    public void Decimal_precision_28_loads_clean_on_sqlserver() =>
        Assert.Empty(Load(Product("price: { type: decimal, precision: 28 }"), OnlySqlServer));

    [Theory]
    [InlineData("email: { type: string, max: 1000, unique: true }")]
    [InlineData("email: { type: string, unique: true }")]
    [InlineData("kind: { type: enum, values: [A, B], unique: true }")]
    public void The_same_fields_without_a_sqlserver_data_source_load_clean(string field) =>
        Assert.Empty(Load(Product(field), SqliteAndPostgres));

    [Fact]
    public void The_same_key_models_without_a_sqlserver_data_source_load_clean()
    {
        Assert.Empty(Load(TwoPartKey.Replace("{0}", "100") + "\n", SqliteAndPostgres));
        Assert.Empty(Load("entities:\n  Product:\n    id: { type: string, assigned: true, max: 500 }\n    fields:\n      name: { type: string, max: 20 }\n",
            SqliteAndPostgres));
    }

    [Fact]
    public void KARU728_belongs_to_whatever_limits_the_caller_passes()
    {
        // Karu.Model names no dialect in the rule: a limit record with the members is all it takes.
        var strict = new DialectLimits("sqlite", 15, MaxIndexKeyBytes: 100, MaxPrimaryKeyBytes: 40);
        var ds = "default: { dialect: sqlite, file: data/shop.db }\n";
        var d = EntityIdTests.WithFolder(Product("email: { type: string, max: 60, unique: true }"), null,
            root => Assert.Single(ModelLoader.Load(root, strict).Diagnostics), datasources: ds);
        Assert.Equal(Codes.KeySizeAboveDialect, d.Code);
        Assert.Equal("unique string 'email' needs max 50 or less on sqlite (an index key holds at most 100 bytes)", d.Message);
    }

    [Fact]
    public void SQL_Server_limits_are_a_known_dialect_with_the_design_values()
    {
        Assert.Equal(new DialectLimits("sqlserver", 28, 1700, 900), DialectLimits.SqlServer);
        Assert.Equal(["sqlite", "postgresql", "sqlserver"], DialectLimits.Known.Select(l => l.Dialect));
        Assert.Null(DialectLimits.Sqlite.MaxIndexKeyBytes);
        Assert.Null(DialectLimits.PostgreSql.MaxPrimaryKeyBytes);
    }

    [Fact]
    public void A_declared_dialect_without_a_limits_entry_gets_no_limit_checks()
    {
        // What a caller passing only the sqlite and postgresql limits (the CLI before group 9) gets on a sqlserver model:
        // the dialect is accepted and none of its limits are checked.
        var app = Product("email: { type: string, max: 1000, unique: true }");
        var diagnostics = EntityIdTests.WithFolder(app, null,
            root => ModelLoader.Load(root, [DialectLimits.Sqlite, DialectLimits.PostgreSql]).Diagnostics, datasources: OnlySqlServer);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void Limit_checks_refuse_only_what_the_declared_dialects_limit()
    {
        var app = Product("email: { type: string, max: 1000, unique: true }");
        // Known holds all three, but only declared dialects count.
        Assert.Empty(EntityIdTests.WithFolder(app, null, root => ModelLoader.Load(root, DialectLimits.Known).Diagnostics,
            datasources: SqliteAndPostgres));
        Assert.Empty(EntityIdTests.WithFolder(app, null, root => ModelLoader.Load(root, [DialectLimits.Sqlite, DialectLimits.PostgreSql]).Diagnostics,
            datasources: SqliteAndSqlServer));
    }

    // ---- 4.3 sql queries, mapped models ----

    const string QueryApp = """
        entities:
          Product:
            fields:
              name: { type: string, required: true }
        queries:
          ProductNames:
            sql: ProductNames
            columns: { name: string }
            reads: [Product]
        permissions:
          Product: { read: [Manager] }
          ProductNames: [Manager]
        """;

    [Fact]
    public void A_sqlserver_data_source_without_the_read_only_login_is_KARU202_at_the_data_source()
    {
        var diagnostics = ModelLoader.Load(Fixture("sqlserver-sql-query-without-read-only-login")).Diagnostics;
        var d = Assert.Single(diagnostics);
        Assert.Equal((Codes.MissingRequired, Severity.Error, "infra/datasources.yaml", 2, 1), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.Equal("a sqlserver data source needs 'readOnlyConnectionEnv' when the model has sql queries; add it to 'sql', e.g. readOnlyConnectionEnv: KARU_SQLSERVER_READONLY", d.Message);
    }

    [Fact]
    public void A_sqlserver_sql_file_and_the_read_only_login_load_clean()
    {
        Assert.Empty(ModelLoader.Load(Fixture("sqlserver-sql-query-with-file")).Diagnostics);
        var result = MetamodelBuilder.Build(Fixture("sqlserver-sql-query-with-file"));
        Assert.Empty(result.Diagnostics);
        Assert.Equal("KARU_SQLSERVER_READONLY", result.Model!.DataSources.Single(s => s.Name == "sql").ReadOnlyConnectionEnv);
        Assert.Null(result.Model.DataSources.Single(s => s.Name == "default").ReadOnlyConnectionEnv);
    }

    [Fact]
    public void Without_sql_queries_the_read_only_login_is_not_needed_and_allowed()
    {
        Assert.Empty(ModelLoader.Load(Fixture("sqlserver-declared")).Diagnostics);
        Assert.Empty(Load("entities: {}\n",
            "default: { dialect: sqlite, file: data/shop.db }\nsql: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, readOnlyConnectionEnv: KARU_SQLSERVER_READ }\n"));
    }

    [Fact]
    public void The_read_only_login_on_postgresql_is_KARU704_at_the_key()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("postgresql-read-only-env")).Diagnostics);
        Assert.Equal((Codes.KeyOfOtherDialect, Severity.Error, "infra/datasources.yaml", 2, 58), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.Equal("'readOnlyConnectionEnv' belongs to a sqlserver data source; remove it from 'postgres'", d.Message);
    }

    [Fact]
    public void The_read_only_login_on_sqlite_is_KARU704_and_a_malformed_name_is_a_schema_error()
    {
        var d = Single("entities: {}\n", "default: { dialect: sqlite, file: data/shop.db, readOnlyConnectionEnv: KARU_R }\n", Codes.KeyOfOtherDialect);
        Assert.Equal("'readOnlyConnectionEnv' belongs to a sqlserver data source; remove it from 'default'", d.Message);
        var bad = Load("entities: {}\n", "default: { dialect: sqlite, file: data/shop.db }\nsql: { dialect: sqlserver, connectionEnv: KARU_A, readOnlyConnectionEnv: lower }\n");
        Assert.Contains(bad, x => x.Severity == Severity.Error && x.Line == 2);
    }

    [Fact]
    public void Every_sqlserver_data_source_without_the_login_gets_its_own_KARU202()
    {
        var ds = "default: { dialect: sqlite, file: data/shop.db }\nsql: { dialect: sqlserver, connectionEnv: KARU_A }\n" +
                 "sql2: { dialect: sqlserver, connectionEnv: KARU_B, readOnlyConnectionEnv: KARU_BR }\nsql3: { dialect: sqlserver, connectionEnv: KARU_C }\n";
        var found = EntityIdTests.WithFolder(QueryApp + "\n", null, root =>
        {
            foreach (var d in new[] { "sqlite", "sqlserver" })
                File.WriteAllText(Path.Combine(root, $"features/shop/ProductNames.{d}.sql"), "select name from shop_product");
            return ModelLoader.Load(root).Diagnostics.Where(x => x.Code == Codes.MissingRequired).Select(x => x.Line).ToList();
        }, datasources: ds);
        Assert.Equal([2, 4], found);
    }

    [Fact]
    public void A_missing_sqlserver_file_is_KARU327_naming_the_data_source()
    {
        var found = EntityIdTests.WithFolder(QueryApp + "\n", null, root =>
        {
            File.WriteAllText(Path.Combine(root, "features/shop/ProductNames.sqlite.sql"), "select name from shop_product");
            return ModelLoader.Load(root).Diagnostics.Single(x => x.Code == Codes.SqlFile);
        }, datasources: "default: { dialect: sqlite, file: data/shop.db }\nsql: { dialect: sqlserver, connectionEnv: KARU_A, readOnlyConnectionEnv: KARU_AR }\n");
        Assert.Contains("features/shop/ProductNames.sqlserver.sql is missing for data source 'sql'", found.Message);
    }

    [Fact]
    public void A_GO_line_in_a_sqlserver_file_is_KARU327_at_that_line()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("sqlserver-sql-file-go")).Diagnostics);
        Assert.Equal((Codes.SqlFile, Severity.Error, "features/catalogue/BrandSummary.sqlserver.sql", 5, 1), (d.Code, d.Severity, d.File, d.Line, d.Col));
        Assert.Equal("a sql query file is sent to SQL Server as one batch; remove the GO line", d.Message);
    }

    [Fact]
    public void A_bracketed_table_name_in_a_sqlserver_file_is_checked_against_reads()
    {
        var found = EntityIdTests.WithFolder(QueryApp.Replace("entities:", "entities:\n  Brand:\n    fields:\n      name: { type: string }") + "\n", null, root =>
        {
            File.WriteAllText(Path.Combine(root, "features/shop/ProductNames.sqlite.sql"), "select name from shop_product");
            File.WriteAllText(Path.Combine(root, "features/shop/ProductNames.sqlserver.sql"), "select p.name\nfrom [shop_product] p\njoin [shop_brand] b on 1 = 1");
            return ModelLoader.Load(root).Diagnostics.Where(x => x.Code == Codes.SqlFile).ToList();
        }, datasources: "default: { dialect: sqlite, file: data/shop.db }\nsql: { dialect: sqlserver, connectionEnv: KARU_A, readOnlyConnectionEnv: KARU_AR }\n");
        var d = Assert.Single(found);
        Assert.Equal(3, d.Line);
        Assert.Contains("reads 'shop_brand' (entity 'Shop.Brand'), which reads of 'ProductNames' does not list", d.Message);
    }

    [Fact]
    public void Legacy_orders_with_a_sqlserver_data_source_loads_with_no_KARU727_and_one_KARU726_warning_at_sql()
    {
        var diagnostics = ModelLoader.Load(Fixture("sqlserver-mapped-entity")).Diagnostics;
        Assert.DoesNotContain(diagnostics, d => d.Code == "KARU727");
        Assert.DoesNotContain(diagnostics, d => d.Severity == Severity.Error);
        var d = Assert.Single(diagnostics);
        Assert.Equal((Codes.PlatformSchemaMissing, Severity.Warning, "infra/datasources.yaml", 3, 1), (d.Code, d.Severity, d.File, d.Line, d.Col));
    }

    [Fact]
    public void A_mapped_model_with_a_sqlserver_platform_schema_set_gets_no_KARU726()
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-ss-g1-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectory(Fixture("sqlserver-mapped-entity"), root);
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"),
                File.ReadAllText(Path.Combine(root, "infra/datasources.yaml")).Replace("KARU_SQLSERVER }", "KARU_SQLSERVER, platformSchema: karu }"));
            Assert.Empty(ModelLoader.Load(root).Diagnostics);
        }
        finally { Directory.Delete(root, true); }
    }

    static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }

    [Theory]
    [InlineData("backoffice")]
    [InlineData("legacy-orders")]
    public void The_samples_stay_valid_with_every_known_limit(string sample)
    {
        var path = Path.GetFullPath(Path.Combine(TestPaths.Schemas, "..", "samples", sample));
        Assert.Empty(ModelLoader.Load(path, DialectLimits.Known).Diagnostics);
    }
}
