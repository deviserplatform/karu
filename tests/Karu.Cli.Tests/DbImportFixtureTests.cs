using Karu.Data.PostgreSql;
using Karu.Data.Providers;
using Karu.Data.Sqlite;
using Karu.Metamodel;
using Karu.Model;

namespace Karu.Cli.Tests;

/// <summary><c>karu db import</c> on the legacy-orders fixtures (add-db-import 4.1 to 4.3; model-import spec "Fixture round
/// trips" and design D13/D14): the generated files equal the committed goldens, <c>validate</c>, <c>fmt --check</c> and
/// <c>db verify</c> accept the folder, a second import is byte-identical, and the imported mapping is compared with the
/// committed sample entity by entity. The goldens are read from <c>tests/Karu.Cli.Tests/golden/db-import/</c> in the source
/// tree, found from <c>Karu.slnx</c> as <see cref="DbVerifyCommandTests.SamplePath"/> finds the sample.</summary>
[Collection(CliCollection.Name)]
public sealed class DbImportFixtureTests : IDisposable
{
    private const string PgVariable = "KARU_IMPORT_PG";
    private const string TestSchema = "TEST_SCHEMA";
    private const string SqlServerVariable = "KARU_IMPORT_SS";

    private const string StarterApp = "schemaVersion: 1\nname: x\nfeatures: []\n";

    private const string StarterDataSources =
        "default: { dialect: sqlite, file: data/app.db }\n" +
        "postgres: { dialect: postgresql, connectionEnv: KARU_IMPORT_PG }\n";

    // A model that declares a SQLite data source cannot hold `schema:` in its storage (KARU720), so the starter of the
    // `--schema` import declares PostgreSQL only (as its required `default`).
    private const string PostgresDataSources = "default: { dialect: postgresql, connectionEnv: KARU_IMPORT_PG }\n";

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-dbimportfix-" + Guid.NewGuid().ToString("N"));
    private readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    private readonly string? _sqlServer = Environment.GetEnvironmentVariable(SqlServerVariable);

    public DbImportFixtureTests()
    {
        Directory.CreateDirectory(_tmp);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        Environment.SetEnvironmentVariable(SqlServerVariable, _sqlServer);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    // ---- helpers ----

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static string Golden(string dialect, string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "tests", "Karu.Cli.Tests", "golden", "db-import", dialect, file)).Replace("\r\n", "\n");

    private static string Read(string root, string relative) =>
        File.ReadAllText(Path.Combine(root, relative)).Replace("\r\n", "\n");

    private static string Sample(string relative) =>
        File.ReadAllText(Path.Combine(DbVerifyCommandTests.SamplePath(), relative)).Replace("\r\n", "\n");

    private static void Execute(Karu.Data.Dialect.IDialectProvider provider, string sql)
    {
        using var c = provider.Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>A starter folder whose <c>default</c> SQLite file is built from the sample's <c>fixtures/sqlite.sql</c>.</summary>
    private string Starter(string name = "starter")
    {
        var root = Path.Combine(_tmp, name);
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        File.WriteAllText(Path.Combine(root, "app.yaml"), StarterApp);
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), StarterDataSources);
        Execute(new SqliteProvider(Path.Combine(root, "data", "app.db")), Sample("fixtures/sqlite.sql"));
        return root;
    }

    private string PostgresStarter(string name = "starter-pg")
    {
        var root = Path.Combine(_tmp, name);
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        File.WriteAllText(Path.Combine(root, "app.yaml"), StarterApp);
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), PostgresDataSources);
        return root;
    }

    private static (int Code, string Out, string Err) Cli(Func<string, string?>? env, params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = env is null ? Program.Run(args, o, e) : DbCommand.Run(args[1..], o, e, env);
        return (code, o.ToString().Replace("\r\n", "\n"), e.ToString().Replace("\r\n", "\n"));
    }

    private static Func<string, string?> PgEnv(PgSchema schema) =>
        k => k == PgVariable ? schema.ConnectionString : null;

    private static string[] ImportArgs(string root, string datasource, params string[] more) =>
        ["db", "import", root, "--datasource", datasource, "--feature", "sales", .. more];

    /// <summary>The stdout lines before the first <c>wrote</c> line: the import diagnostics.</summary>
    private static string DiagnosticsOf(string stdout)
    {
        var lines = stdout.Split('\n').TakeWhile(l => !l.StartsWith("wrote ", StringComparison.Ordinal));
        return string.Join("\n", lines);
    }

    private static string Fingerprint(string root) => string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "data" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)
        .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/') + "\n" + File.ReadAllText(f)));

    private static AppModel Load(string root)
    {
        var build = MetamodelBuilder.Build(root, DataSources.Known);
        Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
        return build.Model!;
    }

    private static void AssertFixedPoint(string root)
    {
        var validate = Cli(null, "validate", root);
        Assert.True(validate.Code == 0, validate.Out + validate.Err);
        var fmt = Cli(null, "fmt", "--check", root);
        Assert.True(fmt.Code == 0, fmt.Out + fmt.Err);
    }

    private static void AssertGolden(string dialect, string file, string actual)
    {
        Assert.Equal(Golden(dialect, file), actual);
    }

    // ---- 4.1 SQLite ----

    [Fact]
    public void Sqlite_fixture_round_trip_equals_the_goldens_and_the_folder_checks_out()
    {
        var root = Starter();
        var r = Cli(null, ImportArgs(root, "default"));
        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.Equal("", r.Err);

        AssertGolden("sqlite", "diagnostics.txt", DiagnosticsOf(r.Out) + "\n");
        AssertGolden("sqlite", "sales.app.yaml", Read(root, "features/sales/sales.app.yaml"));
        AssertGolden("sqlite", "sales.storage.yaml", Read(root, "infra/storage/sales.yaml"));
        AssertGolden("sqlite", "app.yaml", Read(root, "app.yaml"));
        Assert.Equal(StarterDataSources, Read(root, "infra/datasources.yaml"));
        Assert.EndsWith("wrote features/sales/sales.app.yaml\nwrote infra/storage/sales.yaml\nwrote app.yaml\n" +
            "imported 10 of 10 tables and views into feature sales\n", r.Out);

        AssertFixedPoint(root);
        var verify = Cli(null, "db", "verify", root);
        Assert.True(verify.Code == 0, verify.Out + verify.Err);
        Assert.DoesNotContain(verify.Out.Split('\n'), l => l.StartsWith("error ", StringComparison.Ordinal));
        Assert.Contains("mapped tables match the model", verify.Out);
    }

    [Fact]
    public void Sqlite_fixture_imported_twice_is_byte_identical()
    {
        var first = Starter("first");
        var second = Starter("second");
        var a = Cli(null, ImportArgs(first, "default"));
        var b = Cli(null, ImportArgs(second, "default"));
        Assert.Equal(0, a.Code);
        Assert.Equal(0, b.Code);
        Assert.Equal(a.Out.Replace(first, "<root>"), b.Out.Replace(second, "<root>"));
        Assert.Equal(Fingerprint(first), Fingerprint(second));
        AssertFixedPoint(first);
        AssertFixedPoint(second);
    }

    [Fact]
    public void Sqlite_fixed_length_code_keeps_its_declared_type_and_the_length()
    {
        var root = Starter();
        Assert.Equal(0, Cli(null, ImportArgs(root, "default")).Code);
        Assert.Contains("customerCode: { column: CustomerCode, type: CHAR(8) }", Read(root, "infra/storage/sales.yaml"));
        Assert.Contains("customerCode: { type: string, max: 8 }", Read(root, "features/sales/sales.app.yaml"));
        var code = Load(root).Entities.Single(e => e.Name == "Customers").Field("customerCode")!;
        Assert.True(code.FixedLength);
        Assert.Equal(8m, code.Max);
    }

    // ---- 4.2 PostgreSQL ----

    private (string Root, PgSchema Schema) LoadedPostgres()
    {
        var schema = new PgSchema();
        using (var provider = new PostgreSqlProvider(schema.ConnectionString))
            Execute(provider, Sample("fixtures/postgresql.sql"));
        return (PostgresStarter(), schema);
    }

    private static string Unschema(string text, PgSchema schema) => text.Replace(schema.Name, TestSchema, StringComparison.Ordinal);

    [PostgresFact]
    public void Postgresql_fixture_round_trip_equals_the_goldens_and_verify_is_clean()
    {
        var (root, schema) = LoadedPostgres();
        using var _ = schema;
        var env = PgEnv(schema);
        var r = Cli(env, ImportArgs(root, "default", "--schema", schema.Name));
        Assert.True(r.Code == 0, Unschema(r.Out + r.Err, schema));
        Assert.Equal("", r.Err);
        Assert.DoesNotContain(schema.ConnectionString, r.Out);

        AssertGolden("postgresql", "diagnostics.txt", Unschema(DiagnosticsOf(r.Out), schema) + "\n");
        AssertGolden("postgresql", "sales.app.yaml", Unschema(Read(root, "features/sales/sales.app.yaml"), schema));
        AssertGolden("postgresql", "sales.storage.yaml", Unschema(Read(root, "infra/storage/sales.yaml"), schema));
        AssertGolden("postgresql", "app.yaml", Unschema(Read(root, "app.yaml"), schema));
        AssertGolden("postgresql", "datasources.yaml", Unschema(Read(root, "infra/datasources.yaml"), schema));
        Assert.Contains("default: { dialect: postgresql, connectionEnv: KARU_IMPORT_PG, platformSchema: karu_platform }",
            Read(root, "infra/datasources.yaml"));
        Assert.EndsWith("wrote features/sales/sales.app.yaml\nwrote infra/storage/sales.yaml\nwrote app.yaml\n" +
            "wrote infra/datasources.yaml\nimported 10 of 10 tables and views into feature sales\n", r.Out);

        AssertFixedPoint(root);
        var verify = Cli(env, "db", "verify", root, "--datasource", "default");
        Assert.True(verify.Code == 0, Unschema(verify.Out + verify.Err, schema));
        Assert.DoesNotContain(verify.Out.Split('\n'), l => l.StartsWith("error ", StringComparison.Ordinal));
        Assert.Contains("mapped tables match the model", verify.Out);
        Assert.DoesNotContain(schema.ConnectionString, verify.Out + verify.Err);
    }

    [PostgresFact]
    public void Postgresql_fixture_imported_twice_is_byte_identical()
    {
        var (first, schema) = LoadedPostgres();
        using var _ = schema;
        var second = PostgresStarter("second-pg");
        var env = PgEnv(schema);
        var a = Cli(env, ImportArgs(first, "default", "--schema", schema.Name));
        var b = Cli(env, ImportArgs(second, "default", "--schema", schema.Name));
        Assert.Equal(0, a.Code);
        Assert.Equal(0, b.Code);
        Assert.Equal(Fingerprint(first), Fingerprint(second));
        AssertFixedPoint(first);
    }

    [PostgresFact]
    public void Postgresql_fixture_physical_types_follow_the_spec_scenarios()
    {
        var (root, schema) = LoadedPostgres();
        using var _ = schema;
        Assert.Equal(0, Cli(PgEnv(schema), ImportArgs(root, "default", "--schema", schema.Name)).Code);
        var storage = Unschema(Read(root, "infra/storage/sales.yaml"), schema);
        Assert.Contains("id: { column: OrderID, generate: identity, type: integer }", storage);           // Identity key
        Assert.Contains("orderDate: { column: OrderDate, type: timestamp }", storage);                    // Timestamp without time zone
        Assert.Contains("category: { column: category_id, type: smallint }", storage);                    // Reference column type
        Assert.Contains("customerCode: { column: CustomerCode, type: character(8) }", storage);           // Fixed-length code
        var app = Read(root, "features/sales/sales.app.yaml");
        Assert.Contains("ProductSales:", app);                                                            // Product sales view
        Assert.Contains("productName: { type: string", app);
        Assert.Contains("unitsSold:", app);
        var view = storage[storage.IndexOf("  ProductSales:", StringComparison.Ordinal)..];
        Assert.Contains("id: { column: product_id, type: bigint }", view);
        Assert.Contains("readOnly: true", view);
    }

    // ---- 4.3 sample comparison (D13) ----

    private static EntityDef EntityOn(AppModel model, string table) => Assert.Single(model.Entities, e => e.Table == table);

    /// <summary>The columns an entity lists: key, fields (value object parts one by one), soft-delete column, ignore.</summary>
    private static Dictionary<string, FieldDef?> ColumnsOf(EntityDef e)
    {
        // A composite key has no id field: its parts are ordinary fields and are listed with the others.
        var columns = new Dictionary<string, FieldDef?>(StringComparer.Ordinal);
        if (e.Key.Parts.Count == 1) columns[e.Id.Column] = e.Id;
        foreach (var f in e.Fields.Where(f => !(e.Key.Parts.Count == 1 && f == e.Id) && f.HasColumn && !f.IsPlatform))
        {
            if (f.Type == FieldType.Value) foreach (var part in f.Parts) columns[part.Column] = part;
            else columns[f.Column] = f;
        }
        if (e.SoftDelete.Column is { } soft) columns.TryAdd(soft, null);
        foreach (var ignored in e.Storage.Ignore) columns.TryAdd(ignored, null);
        return columns;
    }

    private static string Shape(FieldDef f) =>
        $"{f.Type}{(f.Required ? "" : "?")}" +
        (f.Type == FieldType.Decimal ? $"({f.Precision},{f.Scale})" : "") +
        (f.Type == FieldType.String && f.Max is { } max ? $"[{max}]" : "") +
        (f.Unique ? " unique" : "") +
        (f.PhysicalType is { } t ? $" <{t}>" : "");

    /// <summary>Every difference between the sample's mapping and the imported one, entity by entity on the same table.</summary>
    private static List<string> Differences(AppModel sample, AppModel imported)
    {
        var diffs = new List<string>();
        foreach (var s in sample.Entities.OrderBy(e => e.Table, StringComparer.Ordinal))
        {
            var i = EntityOn(imported, s.Table);
            Assert.Equal(s.Key.Parts.Select(p => p.Column), i.Key.Parts.Select(p => p.Column));   // same table and key columns, in order
            var sampleColumns = ColumnsOf(s);
            var importColumns = ColumnsOf(i);
            foreach (var (column, field) in sampleColumns)
            {
                Assert.True(importColumns.ContainsKey(column), $"{s.Table}.{column} is neither listed nor ignored in the import");
                var other = importColumns[column];
                if (field?.Target is { } target)                                      // a reference stays a reference to the same table
                {
                    Assert.NotNull(other?.Target);
                    Assert.Equal(target.Table, other!.Target!.Table);
                }
                var a = field is null ? "(not a field)" : Shape(field);
                var b = other is null ? "(not a field)" : Shape(other);
                if (a != b) diffs.Add($"{s.Table}.{column}: {a} -> {b}");
            }
            if (s.ReadOnly != i.ReadOnly) diffs.Add($"{s.Table}: readOnly {s.ReadOnly} -> {i.ReadOnly}");
            if (s.SoftDelete.Kind != i.SoftDelete.Kind) diffs.Add($"{s.Table}: softDelete {s.SoftDelete.Kind} -> {i.SoftDelete.Kind}");
            if (s.Key.Parts.Count != i.Key.Parts.Count) diffs.Add($"{s.Table}: key parts {s.Key.Parts.Count} -> {i.Key.Parts.Count}");
            if (s.Key.Parts.Count == 1 && i.Key.Parts.Count == 1)
            {
            if (s.Key.Type != i.Key.Type) diffs.Add($"{s.Table}: key type {s.Key.Type} -> {i.Key.Type}");
            if (s.Key.Assigned != i.Key.Assigned) diffs.Add($"{s.Table}: assigned key {s.Key.Assigned} -> {i.Key.Assigned}");
            if (s.Storage.KeyGeneration != i.Storage.KeyGeneration) diffs.Add($"{s.Table}: key {s.Storage.KeyGeneration} -> {i.Storage.KeyGeneration}");
            if (s.Id.PhysicalType != i.Id.PhysicalType) diffs.Add($"{s.Table}: id type {s.Id.PhysicalType ?? "-"} -> {i.Id.PhysicalType ?? "-"}");
            }
            if (s.Storage.DeleteMode != i.Storage.DeleteMode) diffs.Add($"{s.Table}: delete {s.Storage.DeleteMode} -> {i.Storage.DeleteMode}");
        }
        return diffs;
    }

    [Fact]
    public void Sqlite_import_matches_the_sample_apart_from_the_known_differences()
    {
        var root = Starter();
        Assert.Equal(0, Cli(null, ImportArgs(root, "default")).Code);
        var sample = Load(DbVerifyCommandTests.SamplePath());
        var imported = Load(root);
        Assert.Equal(sample.Entities.Count(), imported.Entities.Count());
        Assert.All(imported.Entities, e => Assert.Null(e.Schema));
        Assert.Equal(["Categories", "Customers", "Employees", "OrderDetails", "OrderItems", "Orders", "ProductSales", "Products", "Shippers", "Territories"],
            imported.Entities.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(SqliteDifferences, Differences(sample, imported));
        AssertNamedDifferences(sample, imported);
        var price = EntityOn(imported, "products").Field("unitPrice")!;
        Assert.Equal((FieldType.Decimal, FieldDef.DefaultPrecision, FieldDef.DefaultScale), (price.Type, price.Precision, price.Scale));
        Assert.Contains("units_sold", EntityOn(imported, "product_sales").Storage.Ignore);
        Assert.Null(EntityOn(imported, "product_sales").Field("unitsSold"));
    }

    [PostgresFact]
    public void Postgresql_import_matches_the_sample_apart_from_the_known_differences()
    {
        var (root, schema) = LoadedPostgres();
        using var _ = schema;
        Assert.Equal(0, Cli(PgEnv(schema), ImportArgs(root, "default", "--schema", schema.Name)).Code);
        var sample = Load(DbVerifyCommandTests.SamplePath());
        var imported = Load(root);
        Assert.Equal(sample.Entities.Count(), imported.Entities.Count());
        Assert.All(imported.Entities, e => Assert.Equal(schema.Name, e.Schema));
        Assert.Equal(PostgresqlDifferences, Differences(sample, imported));
        AssertNamedDifferences(sample, imported);
        var price = EntityOn(imported, "products").Field("unitPrice")!;
        Assert.Equal((FieldType.Decimal, 10, 2), (price.Type, price.Precision, price.Scale));
        Assert.Equal(FieldType.Int, EntityOn(imported, "product_sales").Field("unitsSold")!.Type);
    }


    /// <summary>The differences D13 names, on both dialects.</summary>
    private static void AssertNamedDifferences(AppModel sample, AppModel imported)
    {
        // RowVersion: ignored in the sample, rowVersion: int? in the import.
        Assert.Contains("RowVersion", EntityOn(sample, "Customers").Storage.Ignore);
        var rowVersion = EntityOn(imported, "Customers").Field("rowVersion")!;
        Assert.Equal((FieldType.Int, false, "RowVersion"), (rowVersion.Type, rowVersion.Required, rowVersion.Column));
        Assert.DoesNotContain("RowVersion", EntityOn(imported, "Customers").Storage.Ignore);

        // City/Country: the sample's value object `place`, two string fields in the import.
        var place = EntityOn(sample, "Customers").Field("place")!;
        Assert.Equal(FieldType.Value, place.Type);
        Assert.Equal(["City", "Country"], place.Parts.Select(p => p.Column));
        var customers = EntityOn(imported, "Customers");
        Assert.Null(customers.Field("place"));
        Assert.Equal((FieldType.String, 30m), (customers.Field("city")!.Type, customers.Field("city")!.Max));
        Assert.Equal((FieldType.String, 15m), (customers.Field("country")!.Type, customers.Field("country")!.Max));

        // is_deleted and CancelledAt: soft-delete columns in the sample, optional fields in the import.
        Assert.Equal(("is_deleted", SoftDeleteKind.Flag), (EntityOn(sample, "products").SoftDelete.Column, EntityOn(sample, "products").SoftDelete.Kind));
        Assert.Equal(("CancelledAt", SoftDeleteKind.Timestamp), (EntityOn(sample, "Orders").SoftDelete.Column, EntityOn(sample, "Orders").SoftDelete.Kind));
        Assert.Equal((FieldType.Bool, false), (EntityOn(imported, "products").Field("isDeleted")!.Type, EntityOn(imported, "products").Field("isDeleted")!.Required));
        Assert.Equal((FieldType.DateTime, false), (EntityOn(imported, "Orders").Field("cancelledAt")!.Type, EntityOn(imported, "Orders").Field("cancelledAt")!.Required));
        Assert.Equal(SoftDeleteKind.None, EntityOn(imported, "products").SoftDelete.Kind);

        // Employees: read-only in the sample, writable (identity) in the import.
        Assert.True(EntityOn(sample, "employees").ReadOnly);
        Assert.False(EntityOn(imported, "employees").ReadOnly);
        Assert.Equal(KeyGeneration.Identity, EntityOn(imported, "employees").Storage.KeyGeneration);

        // Territory references a shipper: a string key of at most 20 characters, and a reference that takes the key type of the
        // shippers table (uuid on PostgreSQL, string on SQLite where TEXT has no uuid type).
        var territory = EntityOn(imported, "territories");
        Assert.Equal((KeyType.String, true, 20), (territory.Key.Type, territory.Key.Assigned, (int)territory.Key.MaxLength!));
        var shipper = territory.Field("shipper")!;
        Assert.Equal(FieldType.Ref, shipper.Type);
        Assert.Equal("shippers", shipper.Target!.Table);
        Assert.Equal(EntityOn(imported, "shippers").Key.Type, shipper.Target.KeyType);

        // The view stays read-only on both sides; unit_price is optional in the import (column DEFAULT 0).
        Assert.True(EntityOn(sample, "product_sales").ReadOnly);
        Assert.True(EntityOn(imported, "product_sales").ReadOnly);
        Assert.True(EntityOn(sample, "products").Field("unitPrice")!.Required);
        Assert.False(EntityOn(imported, "products").Field("unitPrice")!.Required);
    }

    // The D13 known differences, asserted in full so that a later change to either side fails the test. Reasons:
    //  - a key, reference and (PostgreSQL) timestamp column carries its physical type in the import (D5); on SQLite the import
    //    writes none, where the sample names smallint/timestamp;
    //  - char(8) is written as the database reports it: CHAR(8) as declared on SQLite, character(8) on PostgreSQL;
    //  - RowVersion, is_deleted and CancelledAt are fields, and no softDelete/delete key is written (deletes stay disabled);
    //  - NOT NULL columns with a default (unit_price, discontinued) and the columns of a view are optional;
    //  - Shippers and Territories keep their hard delete in the sample only: the import writes no delete key (deletes stay disabled);
    //  - on SQLite a uuid key is TEXT, so the import maps shippers.shipper_id as an assigned string key (max 255, with the
    //    "review max" warning) where the sample says `id: uuid` with `generate: default`; on PostgreSQL the uuid column and its
    //    gen_random_uuid() default import as `id: uuid`, `generate: default` and agree with the sample;
    //  - Employees is writable (identity); on SQLite unit_price REAL is decimal(15,2) and product_sales.units_sold is ignored.
    private static readonly List<string> SqliteDifferences =
    [
        "Customers.CustomerCode: String?[8] <char(8)> -> String?[8] <CHAR(8)>",
        "Customers.RowVersion: (not a field) -> Int?",
        "Orders.OrderDate: DateTime <timestamp> -> DateTime",
        "Orders.CancelledAt: (not a field) -> DateTime?",
        "Orders: softDelete Timestamp -> None",
        "Orders: delete Soft -> Disabled",
        "categories.category_id: Id unique <smallint> -> Id unique",
        "categories: id type smallint -> -",
        "employees: readOnly True -> False",
        "order_details.removed_at: (not a field) -> DateTime?",
        "order_details: softDelete Timestamp -> None",
        "order_details: delete Soft -> Disabled",
        "order_items: delete Hard -> Disabled",
        "product_sales.product_name: String[40] -> String?[40]",
        "product_sales.units_sold: Int -> (not a field)",
        "products.category_id: Ref? <smallint> -> Ref?",
        "products.unit_price: Decimal(10,2) -> Decimal?(15,2)",
        "products.discontinued: Bool -> Bool?",
        "products.is_deleted: (not a field) -> Bool?",
        "products: softDelete Flag -> None",
        "products: delete Soft -> Disabled",
        "shippers: key type Uuid -> String",
        "shippers: assigned key False -> True",
        "shippers: key Default -> None",
        "shippers: delete Hard -> Disabled",
        "territories: delete Hard -> Disabled"
    ];

    private static readonly List<string> PostgresqlDifferences =
    [
        "Customers.CustomerID: Id unique -> Id unique <integer>",
        "Customers.CustomerCode: String?[8] <char(8)> -> String?[8] <character(8)>",
        "Customers.RowVersion: (not a field) -> Int?",
        "Customers: id type - -> integer",
        "Orders.OrderID: Id unique -> Id unique <integer>",
        "Orders.CustomerID: Ref -> Ref <integer>",
        "Orders.EmployeeID: Ref? -> Ref? <integer>",
        "Orders.CancelledAt: (not a field) -> DateTime? <timestamp>",
        "Orders: softDelete Timestamp -> None",
        "Orders: id type - -> integer",
        "Orders: delete Soft -> Disabled",
        "employees.employee_id: Id unique -> Id unique <integer>",
        "employees: readOnly True -> False",
        "employees: id type - -> integer",
        "order_details.order_id: Ref -> Ref <integer>",
        "order_details.product_id: Ref -> Ref <bigint>",
        "order_details.removed_at: (not a field) -> DateTime? <timestamp>",
        "order_details: softDelete Timestamp -> None",
        "order_details: delete Soft -> Disabled",
        "order_items.order_item_id: Id unique -> Id unique <integer>",
        "order_items.order_id: Ref -> Ref <integer>",
        "order_items.product_id: Ref -> Ref <bigint>",
        "order_items: id type - -> integer",
        "order_items: delete Hard -> Disabled",
        "product_sales.product_id: Id unique -> Id unique <bigint>",
        "product_sales.product_name: String[40] -> String?[40]",
        "product_sales.units_sold: Int -> Int?",
        "product_sales: id type - -> bigint",
        "products.product_id: Id unique -> Id unique <bigint>",
        "products.unit_price: Decimal(10,2) -> Decimal?(10,2)",
        "products.discontinued: Bool -> Bool?",
        "products.is_deleted: (not a field) -> Bool?",
        "products: softDelete Flag -> None",
        "products: id type - -> bigint",
        "products: delete Soft -> Disabled",
        "shippers: delete Hard -> Disabled",
        "territories: delete Hard -> Disabled"
    ];

    // ---- SQL Server (add-sqlserver-existing-databases 7.2) ----

    private const string SqlServerDataSources = "default: { dialect: sqlserver, connectionEnv: KARU_IMPORT_SS }\n";

    private (string Root, SqlServerCliLogin Login) LoadedSqlServer(string name = "starter-ss")
    {
        var login = new SqlServerCliLogin();
        try
        {
            login.Load(Sample("fixtures/sqlserver.sql"));
            var root = Path.Combine(_tmp, name);
            Directory.CreateDirectory(Path.Combine(root, "infra"));
            File.WriteAllText(Path.Combine(root, "app.yaml"), StarterApp);
            File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), SqlServerDataSources);
            return (root, login);
        }
        catch
        {
            login.Dispose();
            throw;
        }
    }

    private static Func<string, string?> SqlServerEnv(SqlServerCliLogin login) =>
        k => k == SqlServerVariable ? login.ConnectionString : null;

    private static string Unlogin(string text, SqlServerCliLogin login) => text.Replace(login.Name, TestSchema, StringComparison.Ordinal);

    [SqlServerCliFact]
    public void Sqlserver_fixture_round_trip_equals_the_goldens_and_verify_is_clean()
    {
        var (root, login) = LoadedSqlServer();
        using var _ = login;
        var env = SqlServerEnv(login);
        var r = Cli(env, ImportArgs(root, "default", "--schema", login.Name));
        Assert.True(r.Code == 0, Unlogin(r.Out + r.Err, login));
        Assert.Equal("", r.Err);
        Assert.DoesNotContain(login.ConnectionString, r.Out);

        AssertGolden("sqlserver", "diagnostics.txt", Unlogin(DiagnosticsOf(r.Out), login) + "\n");
        AssertGolden("sqlserver", "sales.app.yaml", Unlogin(Read(root, "features/sales/sales.app.yaml"), login));
        AssertGolden("sqlserver", "sales.storage.yaml", Unlogin(Read(root, "infra/storage/sales.yaml"), login));
        AssertGolden("sqlserver", "app.yaml", Unlogin(Read(root, "app.yaml"), login));
        AssertGolden("sqlserver", "datasources.yaml", Unlogin(Read(root, "infra/datasources.yaml"), login));
        Assert.Contains("default: { dialect: sqlserver, connectionEnv: KARU_IMPORT_SS, platformSchema: karu_platform }",
            Read(root, "infra/datasources.yaml"));
        Assert.EndsWith("wrote features/sales/sales.app.yaml\nwrote infra/storage/sales.yaml\nwrote app.yaml\n" +
            "wrote infra/datasources.yaml\nimported 10 of 10 tables and views into feature sales\n", r.Out);

        AssertFixedPoint(root);
        var verify = Cli(env, "db", "verify", root, "--datasource", "default");
        Assert.True(verify.Code == 0, Unlogin(verify.Out + verify.Err, login));
        Assert.DoesNotContain(verify.Out.Split('\n'), l => l.StartsWith("error ", StringComparison.Ordinal));
        Assert.Contains("mapped tables match the model", verify.Out);
        Assert.DoesNotContain(login.ConnectionString, verify.Out + verify.Err);
    }

    [SqlServerCliFact]
    public void Sqlserver_fixture_imported_twice_is_byte_identical()
    {
        var (first, login) = LoadedSqlServer();
        using var _ = login;
        var second = Path.Combine(_tmp, "second-ss");
        Directory.CreateDirectory(Path.Combine(second, "infra"));
        File.WriteAllText(Path.Combine(second, "app.yaml"), StarterApp);
        File.WriteAllText(Path.Combine(second, "infra", "datasources.yaml"), SqlServerDataSources);
        var env = SqlServerEnv(login);
        var a = Cli(env, ImportArgs(first, "default", "--schema", login.Name));
        var b = Cli(env, ImportArgs(second, "default", "--schema", login.Name));
        Assert.Equal(0, a.Code);
        Assert.Equal(0, b.Code);
        Assert.Equal(Fingerprint(first), Fingerprint(second));
        AssertFixedPoint(first);
    }

    [SqlServerCliFact]
    public void Sqlserver_fixture_physical_types_follow_the_spec_scenarios()
    {
        var (root, login) = LoadedSqlServer();
        using var _ = login;
        Assert.Equal(0, Cli(SqlServerEnv(login), ImportArgs(root, "default", "--schema", login.Name)).Code);
        var storage = Unlogin(Read(root, "infra/storage/sales.yaml"), login);
        Assert.Contains("dialect: sqlserver", storage);
        Assert.Contains("id: { column: OrderID, generate: identity, type: int }", storage);                // Identity key
        Assert.Contains("orderDate: { column: OrderDate, type: datetime2(3) }", storage);                  // Datetime2 without time zone
        Assert.Contains("cancelledAt: { column: CancelledAt, type: datetime2(3) }", storage);
        Assert.Contains("category: { column: category_id, type: smallint }", storage);                     // Reference column type
        Assert.Contains("customerCode: { column: CustomerCode, type: char(8) }", storage);                 // Fixed-length code
        Assert.DoesNotContain("type: timestamp", storage);
        var view = storage[storage.IndexOf("  ProductSales:", StringComparison.Ordinal)..];
        Assert.Contains("id: { column: product_id, type: bigint }", view);
        Assert.Contains("readOnly: true", view);
    }

    [SqlServerCliFact]
    public void Sqlserver_import_matches_the_sample_apart_from_the_known_differences()
    {
        var (root, login) = LoadedSqlServer();
        using var _ = login;
        Assert.Equal(0, Cli(SqlServerEnv(login), ImportArgs(root, "default", "--schema", login.Name)).Code);
        var sample = Load(DbVerifyCommandTests.SamplePath());
        var imported = Load(root);
        Assert.Equal(sample.Entities.Count(), imported.Entities.Count());
        Assert.All(imported.Entities, e => Assert.Equal(login.Name, e.Schema));
        Assert.Equal(SqlServerDifferences, Differences(sample, imported));
        AssertNamedDifferences(sample, imported);
        var price = EntityOn(imported, "products").Field("unitPrice")!;
        Assert.Equal((FieldType.Decimal, 10, 2), (price.Type, price.Precision, price.Scale));
    }

    // The sample is compared in its committed form (dialect: postgresql, `type: timestamp`). As on PostgreSQL, a key, reference and
    // date-time column carries its physical type in the import (int, bigint, datetime2(3)); the sample names none but smallint.
    // char(8) and the NOT NULL view columns agree with the sample. Unlike PostgreSQL, product_sales.units_sold is int (SUM of
    // smallint, COALESCE) and so raises no 32-bit warning, and product_sales.product_name stays required.
    private static readonly List<string> SqlServerDifferences =
    [
        "Customers.CustomerID: Id unique -> Id unique <int>",
        "Customers.RowVersion: (not a field) -> Int?",
        "Customers: id type - -> int",
        "Orders.OrderID: Id unique -> Id unique <int>",
        "Orders.CustomerID: Ref -> Ref <int>",
        "Orders.EmployeeID: Ref? -> Ref? <int>",
        "Orders.OrderDate: DateTime <timestamp> -> DateTime <datetime2(3)>",
        "Orders.CancelledAt: (not a field) -> DateTime? <datetime2(3)>",
        "Orders: softDelete Timestamp -> None",
        "Orders: id type - -> int",
        "Orders: delete Soft -> Disabled",
        "employees.employee_id: Id unique -> Id unique <int>",
        "employees: readOnly True -> False",
        "employees: id type - -> int",
        "order_details.order_id: Ref -> Ref <int>",
        "order_details.product_id: Ref -> Ref <bigint>",
        "order_details.removed_at: (not a field) -> DateTime? <datetime2(3)>",
        "order_details: softDelete Timestamp -> None",
        "order_details: delete Soft -> Disabled",
        "order_items.order_item_id: Id unique -> Id unique <int>",
        "order_items.order_id: Ref -> Ref <int>",
        "order_items.product_id: Ref -> Ref <bigint>",
        "order_items: id type - -> int",
        "order_items: delete Hard -> Disabled",
        "product_sales.product_id: Id unique -> Id unique <bigint>",
        "product_sales.units_sold: Int -> Int?",
        "product_sales: id type - -> bigint",
        "products.product_id: Id unique -> Id unique <bigint>",
        "products.unit_price: Decimal(10,2) -> Decimal?(10,2)",
        "products.discontinued: Bool -> Bool?",
        "products.is_deleted: (not a field) -> Bool?",
        "products: softDelete Flag -> None",
        "products: id type - -> bigint",
        "products: delete Soft -> Disabled",
        "shippers: delete Hard -> Disabled",
        "territories: delete Hard -> Disabled"
    ];
}
