using Karu.Cli;
using Karu.Data.Sqlite;

namespace Karu.Cli.Tests;

/// <summary>CLI tests read and set process-wide variables (KARU_DATASOURCE), so they never run in parallel.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CliCollection
{
    public const string Name = "cli";
}

[Collection(CliCollection.Name)]
public sealed class CliTests : IDisposable
{
    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    readonly List<string> _variables = [];
    string Model => Path.Combine(_tmp, "model");

    public CliTests()
    {
        CopyDir(PilotPath(), Model);
        // Never copy generated state from the pilot: tests start from a model without migrations.
        foreach (var d in new[] { "migrations", "data" })
            if (Directory.Exists(Path.Combine(Model, d))) Directory.Delete(Path.Combine(Model, d), true);
        // The copy is the sample as of its third migration: the customers feature (script 0004) is added back by the
        // tests that check the generator reproduces the committed 0004.
        SampleCustomers.Remove(Model);
        DeclareSqliteOnly();
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        foreach (var v in _variables) Environment.SetEnvironmentVariable(v, null);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    string Datasources => Path.Combine(Model, "infra", "datasources.yaml");

    /// <summary>Only <c>default</c> (SQLite), so tests that do not need PostgreSQL never require its connection variable
    /// or the alignment of a postgresql script folder.</summary>
    void DeclareSqliteOnly()
    {
        File.WriteAllText(Datasources, "default: { dialect: sqlite, file: data/backoffice.db }\n");
        File.Delete(BrandSummaryPostgres); // add-sql-queries: a file of an undeclared dialect is a KARU604 warning
        File.Delete(BrandSummarySqlServer);
    }

    string BrandSummaryPostgres => Path.Combine(Model, "features", "catalogue", "BrandSummary.postgresql.sql");
    string BrandSummarySqlServer => Path.Combine(Model, "features", "catalogue", "BrandSummary.sqlserver.sql");

    /// <summary>
    /// Declares <c>default</c> (SQLite) and <c>postgres</c> with a connection variable unique to this test, so parallel
    /// test processes never share it. Returns the variable name; it starts unset and is cleared on dispose.
    /// </summary>
    string DeclarePostgres()
    {
        var variable = "KARU_TEST_CLI_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        _variables.Add(variable);
        // add-sql-queries: the sample's sql query has a file for every declared dialect (KARU327)
        File.Copy(Path.Combine(PilotPath(), "features", "catalogue", "BrandSummary.postgresql.sql"), BrandSummaryPostgres, overwrite: true);
        File.WriteAllText(Datasources,
            "default: { dialect: sqlite, file: data/backoffice.db }\n" +
            $"postgres: {{ dialect: postgresql, connectionEnv: {variable} }}\n");
        File.Delete(BrandSummarySqlServer); // the copy declares no SQL Server: a sqlserver file would be a KARU604 warning
        return variable;
    }

    /// <summary>Declares <c>default</c> (SQLite), <c>postgres</c> and <c>sqlserver</c>, each connection and read-only
    /// variable unique to this test, and copies both non-SQLite BrandSummary files.</summary>
    void DeclareAllDialects()
    {
        string Variable() { var v = "KARU_TEST_CLI_" + Guid.NewGuid().ToString("N").ToUpperInvariant(); _variables.Add(v); return v; }
        var (pg, ss, ssRead) = (Variable(), Variable(), Variable());
        var queries = Path.Combine(PilotPath(), "features", "catalogue");
        File.Copy(Path.Combine(queries, "BrandSummary.postgresql.sql"), BrandSummaryPostgres, overwrite: true);
        File.Copy(Path.Combine(queries, "BrandSummary.sqlserver.sql"), BrandSummarySqlServer, overwrite: true);
        File.WriteAllText(Datasources,
            "default: { dialect: sqlite, file: data/backoffice.db }\n" +
            $"postgres: {{ dialect: postgresql, connectionEnv: {pg} }}\n" +
            $"sqlserver: {{ dialect: sqlserver, connectionEnv: {ss}, readOnlyConnectionEnv: {ssRead} }}\n");
    }

    static string PilotPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "backoffice");
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    string Sql => Path.Combine(Model, "migrations", "sqlite");
    string PgSql => Path.Combine(Model, "migrations", "postgresql");
    string SsSql => Path.Combine(Model, "migrations", "sqlserver");
    string Snapshot => Path.Combine(Model, "migrations", "model-snapshot.json");

    static string Rel(string path) => Path.GetRelativePath(Directory.GetCurrentDirectory(), path);

    static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    static List<string> Journal(string dbFile)
    {
        var provider = new SqliteProvider(dbFile);
        using var c = provider.Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name FROM karu_migrations ORDER BY name";
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }
    string Db => Path.Combine(Model, "data", "backoffice.db");
    string Catalogue => Path.Combine(Model, "features", "catalogue", "catalogue.app.yaml");

    [Fact]
    public void Validate_valid_model_exits_0()
    {
        var r = Run("validate", Model);
        Assert.Equal(0, r.Code);
        Assert.Contains("model is valid", r.Out);
    }

    // model-loading "Pilot model loads": the sample now holds catalogue.ui.yaml, and validate checks it; extension-loading
    // "Valid sample with extensions": validate also loads the built Catalogue.Extensions and matches its contracts
    [Fact]
    public void Validate_the_sample_with_its_ui_file_prints_model_is_valid()
    {
        Assert.True(File.Exists(Path.Combine(PilotPath(), "features", "catalogue", "catalogue.ui.yaml")));
        var r = Run("validate", PilotPath());
        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.Equal("model is valid", r.Out.Trim());
        Assert.Equal("", r.Err);
    }

    [Fact]
    public void Validate_reports_an_error_in_the_sample_ui_file()
    {
        var ui = Path.Combine(Model, "features", "catalogue", "catalogue.ui.yaml");
        File.WriteAllText(ui, File.ReadAllText(ui).Replace("      - Brand\n", "      - Brnd\n"));
        var r = Run("validate", Model);
        Assert.Equal(1, r.Code);
        Assert.Contains("features/catalogue/catalogue.ui.yaml:", r.Out);
        Assert.Contains("did you mean 'Brand'?", r.Out);
    }

    // ui-metadata "Print the catalogue UI"
    [Fact]
    public void Ui_on_the_sample_catalogue_prints_the_overridden_product_list()
    {
        var r = Run("ui", PilotPath(), "catalogue");
        Assert.True(r.Code == 0, r.Err);
        var pages = System.Text.Json.Nodes.JsonNode.Parse(r.Out)!["pages"]!.AsArray().ToDictionary(p => (string)p!["name"]!);
        Assert.False((bool)pages["ProductList"]!["isDefault"]!);
        Assert.Equal("/api/list/catalogue/ProductList", (string?)pages["ProductList"]!["dataEndpoint"]);
        Assert.True((bool)pages["BrandList"]!["isDefault"]!);
    }

    // ui-metadata "Views printed": the product list's views with labels and conditions, and the items' views
    [Fact]
    public void Ui_on_the_sample_catalogue_prints_the_product_views_and_the_navigation_views()
    {
        var r = Run("ui", PilotPath(), "catalogue");
        Assert.True(r.Code == 0, r.Err);
        var json = System.Text.Json.Nodes.JsonNode.Parse(r.Out)!;
        var pages = json["pages"]!.AsArray().ToDictionary(p => (string)p!["name"]!);
        var views = pages["ProductList"]!["views"]!.AsArray();
        Assert.Equal(["DraftProducts", "ActiveProducts", "DiscontinuedProducts"], views.Select(v => (string)v!["name"]!));
        foreach (var (view, state) in views.Zip(new[] { "Draft", "Active", "Discontinued" }))
        {
            Assert.Equal($"catalogue.pages.ProductList.views.{state}Products", (string?)view!["label"]!["key"]);
            Assert.Equal($"{state} products", (string?)view["label"]!["text"]);
            Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.Nodes.JsonNode.Parse($$"""{"field":"status","op":"eq","value":"{{state}}"}"""), view["where"]),
                view["where"]!.ToJsonString());
        }
        Assert.Null(pages["BrandList"]!["views"]);
        var items = Assert.Single(json["navigation"]!.AsArray())!["items"]!.AsArray();
        Assert.Equal(["ProductList", "ProductList", "ProductList", "ProductList", "BrandList", "CategoryList", "BrandSummaryReport"],
            items.Select(i => (string)i!["page"]!));
        Assert.Equal([null, "DraftProducts", "ActiveProducts", "DiscontinuedProducts", null, null, null],
            items.Select(i => (string?)i!["view"]));
    }

    // ui-metadata "Warehouse metadata" through the CLI: the sample's warehouse.dev may read products only. The runtime
    // side of "Same as the runtime" (this JSON equals that session's GET /api/metadata) is
    // Karu.Runtime.Tests.SampleUiTests, which can host the runtime.
    [Fact]
    public void Ui_on_the_sample_for_warehouse_dev_prints_the_products_pages_only()
    {
        var r = Run("ui", PilotPath(), "--user", "warehouse.dev");
        Assert.True(r.Code == 0, r.Err);
        var json = System.Text.Json.Nodes.JsonNode.Parse(r.Out)!;
        var pages = json["pages"]!.AsArray().ToDictionary(p => (string)p!["name"]!);
        Assert.Equal(["ProductList", "ProductDetail", "karu.MyNotifications"], pages.Keys); // add-notifications: the page is for every caller
        Assert.True(pages["ProductList"]!["actions"] is null || pages["ProductList"]!["actions"]!.AsArray().Count == 0);
        var group = Assert.Single(json["navigation"]!.AsArray());
        Assert.Equal(["Products", "Draft products", "Active products", "Discontinued products"],
            group!["items"]!.AsArray().Select(i => (string)i!["label"]!["text"]!));
        Assert.Equal(3, pages["ProductList"]!["views"]!.AsArray().Count);
    }

    // ui-metadata "Customers in the CLI" (add-children-and-value-objects D12)
    [Fact]
    public void Ui_on_the_sample_customers_prints_three_pages_and_the_addresses_collection_without_a_child_page()
    {
        var r = Run("ui", PilotPath(), "customers");
        Assert.True(r.Code == 0, r.Err);
        var json = System.Text.Json.Nodes.JsonNode.Parse(r.Out)!;
        var pages = json["pages"]!.AsArray().ToDictionary(p => (string)p!["name"]!);
        Assert.Equal(["CustomerList", "CustomerCreate", "CustomerDetail"], pages.Keys);
        var children = pages["CustomerDetail"]!["children"]!.AsArray();
        var addresses = Assert.Single(children)!;
        Assert.Equal(("addresses", "customers/CustomerAddress", "customers.Customer.addresses"),
            ((string)addresses["name"]!, (string)addresses["entity"]!, (string)addresses["label"]!["key"]!));
        Assert.Equal(["label", "address", "preferred"], addresses["fields"]!.AsArray().Select(f => (string)f!["field"]!));
        Assert.Equal("value", (string?)addresses["fields"]![1]!["type"]);
        Assert.Null(pages["CustomerList"]!["children"]);
        // A value field is a form field, never a list column.
        Assert.DoesNotContain("billing", pages["CustomerList"]!["columns"]!.AsArray().Select(c => (string)c!["field"]!));
        Assert.Equal("value", (string?)pages["CustomerCreate"]!["fields"]!.AsArray().Single(f => (string)f!["field"]! == "billing")!["type"]);
        // ui-metadata "Customer list without value fields" and the CLI's "Effective UI command": taxNumber in the list and its
        // requiredWhen on the forms
        Assert.Equal(["number", "name", "email", "segment", "taxNumber", "status", "blockReason"],
            pages["CustomerList"]!["columns"]!.AsArray().Select(c => (string)c!["field"]!));
        foreach (var page in new[] { "CustomerCreate", "CustomerDetail" })
        {
            var tax = pages[page]!["fields"]!.AsArray().Single(f => (string)f!["field"]! == "taxNumber")!;
            Assert.Equal("""{"field":"segment","op":"eq","value":"Business"}""", tax["requiredWhen"]!.ToJsonString());
            Assert.Null(tax["required"]);
        }
    }

    // ui-metadata "Unknown user" on the sample
    [Fact]
    public void Ui_on_the_sample_with_an_unknown_user_exits_2_listing_the_dev_users()
    {
        var r = Run("ui", PilotPath(), "--user", "boss.dev");
        Assert.Equal(2, r.Code);
        Assert.Contains("boss.dev", r.Err);
        Assert.Contains("warehouse.dev", r.Err);
        Assert.Equal("", r.Out);
    }

    // ui-metadata "Unknown feature"
    [Fact]
    public void Ui_on_the_sample_with_an_unknown_feature_exits_2_naming_it()
    {
        var r = Run("ui", PilotPath(), "orders");
        Assert.Equal(2, r.Code);
        Assert.Contains("orders", r.Err);
        Assert.Equal("", r.Out);
    }

    [Fact]
    public void Validate_unknown_field_key_prints_diagnostic_and_summary_exits_1()
    {
        File.WriteAllText(Catalogue, File.ReadAllText(Catalogue).Replace("unique: true, max: 32", "unique: true, max: 32, maxLength: 32"));
        var r = Run("validate", Model);
        Assert.Equal(1, r.Code);
        var lines = r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Matches(@"^features/catalogue/catalogue\.app\.yaml:\d+:\d+: error \d+: ".Replace("\\d+: ", "[A-Z]*\\d+: "), lines[0]);
        Assert.Equal("1 error(s), 0 warning(s)", lines[^1]);
        Assert.Equal(2, lines.Length);
    }

    [Fact]
    public void Validate_without_folder_prints_usage_exits_2()
    {
        var r = Run("validate");
        Assert.Equal(2, r.Code);
        Assert.Contains("Usage: karu", r.Err);
    }

    [Fact]
    public void Version_prints_the_informational_version_and_exits_0()
    {
        var r = Run("--version");
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Err);
        Assert.Equal(Program.Version, r.Out.Trim());
        Assert.Matches(@"^\d+\.\d+\.\d+", r.Out);
        Assert.Contains("--version", Program.Usage);
        Assert.Equal(2, Run("--version", "extra").Code);
    }

    [Fact]
    public void No_arguments_prints_usage_with_three_commands_exits_2()
    {
        var r = Run();
        Assert.Equal(2, r.Code);
        Assert.Contains("validate <folder>", r.Err);
        Assert.Contains("migrations add <folder> [name]", r.Err);
        Assert.Contains("migrate <folder> [--datasource <name>] [--database <file>]", r.Err);
        Assert.Contains("KARU_DATASOURCE", r.Err);
    }

    [Fact]
    public void Migrations_add_first_migration_for_the_pilot_writes_script_and_snapshot()
    {
        var current = File.ReadAllText(Catalogue);
        var at0002 = RewindCatalogueTo0001();
        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(0, r.Code);
        Assert.Contains("0001_create_catalogue.sql", r.Out);
        Assert.Contains("model-snapshot.json", r.Out);
        var sql = File.ReadAllText(Path.Combine(Sql, "0001_create_catalogue.sql"));
        int At(string table) => sql.IndexOf($"CREATE TABLE \"{table}\"", StringComparison.Ordinal);
        Assert.True(At("catalogue_brand") >= 0);
        Assert.True(At("catalogue_brand") < At("catalogue_category"));
        Assert.True(At("catalogue_category") < At("catalogue_product"));
        Assert.Contains("UNIQUE INDEX", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CREATE INDEX \"ix_catalogue_product_brand_id\"", sql);
        Assert.True(File.Exists(Path.Combine(Model, "migrations", "model-snapshot.json")));
        // The committed sample migrations are exactly what the generator produces: 0001 from the catalogue as it was,
        // then 0002 once premium is back (add-extension-sdk D14), then 0003 once the price changes are back
        // (add-handlers-and-events D10).
        var committed = Path.Combine(PilotPath(), "migrations");
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "sqlite", "0001_create_catalogue.sql")), sql);
        File.WriteAllText(Catalogue, at0002);
        var premium = Run("migrations", "add", Model, "add_premium");
        Assert.Equal(0, premium.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0002_add_premium.sql")), Rel(Snapshot)], Lines(premium.Out));
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "sqlite", "0002_add_premium.sql")),
            File.ReadAllText(Path.Combine(Sql, "0002_add_premium.sql")));
        File.WriteAllText(Catalogue, current);
        var priceChange = Run("migrations", "add", Model, "add_price_change");
        Assert.Equal(0, priceChange.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0003_add_price_change.sql")), Rel(Snapshot)], Lines(priceChange.Out));
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "sqlite", "0003_add_price_change.sql")),
            File.ReadAllText(Path.Combine(Sql, "0003_add_price_change.sql")));
        // add-children-and-value-objects D12: with the customers feature back, `add_customers` writes the committed 0004
        // script and the committed snapshot (two new tables, no alter).
        SampleCustomers.Restore(Model, PilotPath());
        var customers = Run("migrations", "add", Model, "add_customers");
        Assert.Equal(0, customers.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0004_add_customers.sql")), Rel(Snapshot)], Lines(customers.Out));
        Assert.Equal(File.ReadAllBytes(Path.Combine(committed, "sqlite", "0004_add_customers.sql")),
            File.ReadAllBytes(Path.Combine(Sql, "0004_add_customers.sql")));
        // add-conditions-audit-row-filter D14: with taxNumber back, `add_tax_number` writes the committed 0005 script and
        // the committed snapshot (one added column).
        SampleCustomers.Restore(Model, PilotPath(), taxNumber: true);
        var taxNumber = Run("migrations", "add", Model, "add_tax_number");
        Assert.Equal(0, taxNumber.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0005_add_tax_number.sql")), Rel(Snapshot)], Lines(taxNumber.Out));
        Assert.Equal(File.ReadAllBytes(Path.Combine(committed, "sqlite", "0005_add_tax_number.sql")),
            File.ReadAllBytes(Path.Combine(Sql, "0005_add_tax_number.sql")));
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "model-snapshot.json")),
            File.ReadAllText(Path.Combine(Model, "migrations", "model-snapshot.json")));
    }

    /// <summary>Puts the copy's catalogue back to its state at the sample's first migration: Product without the
    /// computed <c>premium</c> field, its rule and the contracts that add-extension-sdk added, and without what
    /// add-handlers-and-events added (<see cref="RewindCatalogueTo0002"/>). Returns the text at 0002, so a test can
    /// step forward to it. <c>migrations add</c> loads no extensions, so the extension project may stay.</summary>
    string RewindCatalogueTo0001()
    {
        RewindCatalogueTo0002();
        SampleRowFilter.Remove(Catalogue); // add-conditions-audit-row-filter: no row filter at script 0001
        const string premium = "      premium:        { type: bool, computed: IsPremium, stored: true }\n    rules: [PremiumNeedsWarranty]\n";
        const string contracts = "contracts:\n  IsPremium:            { kind: calculation, input: Product, output: bool }\n" +
            "  PremiumNeedsWarranty: { kind: rule, input: Product }\n\n";
        var at0002 = File.ReadAllText(Catalogue);
        Assert.Contains(premium, at0002);
        Assert.Contains(contracts, at0002);
        File.WriteAllText(Catalogue, at0002.Replace(premium, "").Replace(contracts, ""));
        return at0002;
    }

    /// <summary>Puts the copy's catalogue back to its state at the sample's second migration: without the
    /// <c>PriceChange</c> entity, the <c>ApplyPriceChange</c> and <c>RecordPriceChange</c> contracts, the
    /// <c>RepriceProduct</c> command, the events, the subscribers and their permissions (add-handlers-and-events D10).
    /// Returns the current text so a test can restore it.</summary>
    string RewindCatalogueTo0002()
    {
        string[] added =
        [
            "\n  PriceChange:\n    fields:\n      product: { ref: Product, required: true }\n" +
            "      price:   { type: decimal, required: true, min: 0, precision: 12, scale: 2 }\n" +
            "      percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 }\n",
            "  ApplyPriceChange:     { kind: commandHandler, input: Product }\n" +
            "  RecordPriceChange:    { kind: eventHandler, event: ProductRepriced }\n",
            "  RepriceProduct:\n    on: Product\n    availableWhen: { status: Active }\n" +
            "    input: { percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 } }\n" +
            "    handler: ApplyPriceChange\n    emits: ProductRepriced\n\n" +
            "events:\n  ProductRepriced: { fields: { sku: string, price: decimal, percent: decimal } }\n\n" +
            "subscribers:\n  - { on: ProductRepriced, handler: RecordPriceChange }\n",
            "  PriceChange:        { read: [Manager] }\n  RepriceProduct:     [Manager]\n",
        ];
        var current = File.ReadAllText(Catalogue);
        var rewound = SampleApprovals.Remove(current); // Schema-neutral, but not present at 0002 (add-approvals-engine).
        SampleApprovals.RemoveJobs(Model); // infra/jobs.yaml names RefreshPremium, absent from the rewound catalogue (KARU710).
        foreach (var text in added)
        {
            Assert.Contains(text, rewound);
            rewound = rewound.Replace(text, "");
        }
        File.WriteAllText(Catalogue, rewound);
        return current;
    }

    [Fact]
    public void Migrations_add_again_reports_no_schema_changes()
    {
        Run("migrations", "add", Model, "create_catalogue");
        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(0, r.Code);
        Assert.Contains("no schema changes", r.Out);
        Assert.Single(Directory.GetFiles(Sql));
    }

    [Fact]
    public void Migrations_add_unsupported_change_exits_1_and_writes_nothing()
    {
        Run("migrations", "add", Model, "create_catalogue");
        var before = Directory.GetFiles(Path.Combine(Model, "migrations"), "*", SearchOption.AllDirectories).Order().ToArray();
        var snapshot = File.ReadAllText(Path.Combine(Model, "migrations", "model-snapshot.json"));
        // Two new entities that reference each other: a reference cycle, which stays refused.
        File.WriteAllText(Catalogue, File.ReadAllText(Catalogue).Replace("\nqueries:",
            "  Aisle:\n    fields:\n      name:  { type: string, required: true }\n      shelf: { ref: Shelf }\n\n" +
            "  Shelf:\n    fields:\n      name:  { type: string, required: true }\n      aisle: { ref: Aisle }\n\nqueries:"));
        Assert.Equal(0, Run("validate", Model).Code);

        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(1, r.Code);
        Assert.Contains("Catalogue.Aisle, Catalogue.Shelf: reference cycle", r.Err);
        Assert.Equal(before, Directory.GetFiles(Path.Combine(Model, "migrations"), "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.Equal(snapshot, File.ReadAllText(Path.Combine(Model, "migrations", "model-snapshot.json")));
    }

    [Fact]
    public void Migrations_add_with_format_1_snapshot_exits_1_with_regenerate_message_and_writes_nothing()
    {
        var snapshotPath = Path.Combine(Model, "migrations", "model-snapshot.json");
        Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
        const string v1 = "{\n  \"formatVersion\": 1,\n  \"tables\": []\n}\n";
        File.WriteAllText(snapshotPath, v1);

        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(1, r.Code);
        Assert.Contains("format 1 is not supported", r.Err);
        Assert.Contains("regenerate the migrations", r.Err);
        Assert.Contains("recreate the development database", r.Err);
        Assert.False(Directory.Exists(Sql));
        Assert.Equal([snapshotPath], Directory.GetFiles(Path.Combine(Model, "migrations"), "*", SearchOption.AllDirectories));
        Assert.Equal(v1, File.ReadAllText(snapshotPath));
    }

    [Fact]
    public void Migrations_add_on_invalid_model_exits_1_without_files()
    {
        File.WriteAllText(Catalogue, File.ReadAllText(Catalogue).Replace("unique: true, max: 32", "unique: true, max: 32, maxLength: 32"));
        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(1, r.Code);
        Assert.False(Directory.Exists(Path.Combine(Model, "migrations")));
    }

    [Fact]
    public void Migrate_fresh_creates_database_and_second_run_is_up_to_date()
    {
        Run("migrations", "add", Model, "create_catalogue");
        var first = Run("migrate", Model);
        Assert.Equal(0, first.Code);
        Assert.Contains("0001_create_catalogue.sql", first.Out);
        Assert.True(File.Exists(Db));

        var second = Run("migrate", Model);
        Assert.Equal(0, second.Code);
        Assert.Contains("database is up to date", second.Out);
    }

    [Fact]
    public void Migrate_honours_database_option()
    {
        Run("migrations", "add", Model, "create_catalogue");
        var target = Path.Combine(_tmp, "other", "x.db");
        var r = Run("migrate", Model, "--database", target);
        Assert.Equal(0, r.Code);
        Assert.True(File.Exists(target));
        Assert.False(File.Exists(Db));
    }

    [Fact]
    public void Migrate_failing_script_exits_1_naming_script()
    {
        Directory.CreateDirectory(Sql);
        File.WriteAllText(Path.Combine(Sql, "0001_broken.sql"), "CREATE TABEL nope (id INTEGER);\n");
        var r = Run("migrate", Model);
        Assert.Equal(1, r.Code);
        Assert.Contains("0001_broken.sql", r.Err);
    }

    [Fact]
    public void Migrate_database_built_from_other_scripts_exits_1_and_applies_nothing()
    {
        Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(0, Run("migrate", Model).Code);
        var journalled = Path.GetFileName(Assert.Single(Directory.GetFiles(Sql, "*.sql")));
        File.Move(Path.Combine(Sql, journalled), Path.Combine(Sql, "0001_other_scripts.sql"));

        var r = Run("migrate", Model);

        Assert.Equal(1, r.Code);
        Assert.DoesNotContain("applied", r.Out);
        Assert.Contains(journalled, r.Err);
        Assert.Contains("this database was built from other migration scripts", r.Err);
        Assert.Contains("delete", r.Err);
        Assert.Contains("karu migrate", r.Err);
        Assert.Contains(Path.GetFileName(Db), r.Err);
    }

    // ---- group 6: named data sources and every declared dialect ----

    [Fact]
    public void Validate_model_declaring_sqlite_and_postgresql_exits_0()
    {
        DeclarePostgres();
        var r = Run("validate", Model);
        Assert.Equal(0, r.Code);
        Assert.Contains("model is valid", r.Out);
    }

    [Fact]
    public void Migrations_add_first_migration_for_the_pilot_writes_one_script_per_declared_dialect_and_the_snapshot()
    {
        DeclarePostgres();
        var current = File.ReadAllText(Catalogue);
        var at0002 = RewindCatalogueTo0001();
        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(0, r.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0001_create_catalogue.sql")), Rel(Path.Combine(PgSql, "0001_create_catalogue.sql")), Rel(Snapshot)],
            Lines(r.Out));
        Assert.Equal(["0001_create_catalogue.sql"], Directory.GetFiles(Sql).Select(Path.GetFileName));
        Assert.Equal(["0001_create_catalogue.sql"], Directory.GetFiles(PgSql).Select(Path.GetFileName));

        var pg = File.ReadAllText(Path.Combine(PgSql, "0001_create_catalogue.sql"));
        int At(string table) => pg.IndexOf($"CREATE TABLE \"{table}\"", StringComparison.Ordinal);
        Assert.True(At("catalogue_brand") >= 0);
        Assert.True(At("catalogue_brand") < At("catalogue_category"));
        Assert.True(At("catalogue_category") < At("catalogue_product"));
        Assert.Contains("CREATE INDEX \"ix_catalogue_product_brand_id\"", pg);
        Assert.Contains("UNIQUE INDEX", pg, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("bigint", pg);
        Assert.NotEqual(File.ReadAllText(Path.Combine(Sql, "0001_create_catalogue.sql")), pg);

        // SQLite script and snapshot are unchanged by declaring PostgreSQL (the committed sample files).
        var committed = Path.Combine(PilotPath(), "migrations");
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "sqlite", "0001_create_catalogue.sql")),
            File.ReadAllText(Path.Combine(Sql, "0001_create_catalogue.sql")));
        var committedPg = Path.Combine(committed, "postgresql", "0001_create_catalogue.sql");
        Assert.True(File.Exists(committedPg), committedPg);
        Assert.Equal(File.ReadAllText(committedPg), pg);

        // add-extension-sdk D14: with premium back, `migrations add ... add_premium` writes the committed 0002 scripts
        // of both dialects; add-handlers-and-events D10: with the price changes back, `add_price_change` writes the
        // committed 0003 scripts and the committed snapshot.
        File.WriteAllText(Catalogue, at0002);
        var premium = Run("migrations", "add", Model, "add_premium");
        Assert.Equal(0, premium.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0002_add_premium.sql")), Rel(Path.Combine(PgSql, "0002_add_premium.sql")), Rel(Snapshot)],
            Lines(premium.Out));
        File.WriteAllText(Catalogue, current);
        var priceChange = Run("migrations", "add", Model, "add_price_change");
        Assert.Equal(0, priceChange.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0003_add_price_change.sql")), Rel(Path.Combine(PgSql, "0003_add_price_change.sql")), Rel(Snapshot)],
            Lines(priceChange.Out));
        foreach (var dialect in new[] { "sqlite", "postgresql" })
        foreach (var script in new[] { "0002_add_premium.sql", "0003_add_price_change.sql" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(committed, dialect, script)),
                File.ReadAllBytes(Path.Combine(Model, "migrations", dialect, script)));
        SampleCustomers.Restore(Model, PilotPath());
        var customers = Run("migrations", "add", Model, "add_customers");
        Assert.Equal(0, customers.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0004_add_customers.sql")), Rel(Path.Combine(PgSql, "0004_add_customers.sql")), Rel(Snapshot)],
            Lines(customers.Out));
        foreach (var dialect in new[] { "sqlite", "postgresql" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(committed, dialect, "0004_add_customers.sql")),
                File.ReadAllBytes(Path.Combine(Model, "migrations", dialect, "0004_add_customers.sql")));
        SampleCustomers.Restore(Model, PilotPath(), taxNumber: true);
        var taxNumber = Run("migrations", "add", Model, "add_tax_number");
        Assert.Equal(0, taxNumber.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0005_add_tax_number.sql")), Rel(Path.Combine(PgSql, "0005_add_tax_number.sql")), Rel(Snapshot)],
            Lines(taxNumber.Out));
        foreach (var dialect in new[] { "sqlite", "postgresql" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(committed, dialect, "0005_add_tax_number.sql")),
                File.ReadAllBytes(Path.Combine(Model, "migrations", dialect, "0005_add_tax_number.sql")));
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "model-snapshot.json")), File.ReadAllText(Snapshot));
    }

    [Fact]
    public void Migrations_add_replays_the_sample_history_for_all_three_dialects()
    {
        DeclareAllDialects();
        var current = File.ReadAllText(Catalogue);
        var at0002 = RewindCatalogueTo0001();
        var committed = Path.Combine(PilotPath(), "migrations");
        var update = Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1";

        void Step(string name, string script)
        {
            var r = Run("migrations", "add", Model, name);
            Assert.Equal(0, r.Code);
            Assert.Equal([Rel(Path.Combine(Sql, script)), Rel(Path.Combine(PgSql, script)), Rel(Path.Combine(SsSql, script)), Rel(Snapshot)],
                Lines(r.Out));
            var written = File.ReadAllText(Path.Combine(SsSql, script));
            Assert.DoesNotContain("karu_review(", written);
            Assert.DoesNotContain("Unsupported", written);
            if (update) // only SQL Server scripts are written back; SQLite and PostgreSQL are compared in every run
            {
                Directory.CreateDirectory(Path.Combine(committed, "sqlserver"));
                File.WriteAllBytes(Path.Combine(committed, "sqlserver", script), File.ReadAllBytes(Path.Combine(SsSql, script)));
            }
            foreach (var dialect in new[] { "sqlite", "postgresql", "sqlserver" })
                Assert.Equal(File.ReadAllBytes(Path.Combine(committed, dialect, script)),
                    File.ReadAllBytes(Path.Combine(Model, "migrations", dialect, script)));
        }

        Step("create_catalogue", "0001_create_catalogue.sql");
        File.WriteAllText(Catalogue, at0002);
        Step("add_premium", "0002_add_premium.sql");
        File.WriteAllText(Catalogue, current);
        Step("add_price_change", "0003_add_price_change.sql");
        SampleCustomers.Restore(Model, PilotPath());
        Step("add_customers", "0004_add_customers.sql");
        SampleCustomers.Restore(Model, PilotPath(), taxNumber: true);
        Step("add_tax_number", "0005_add_tax_number.sql");
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "model-snapshot.json")), File.ReadAllText(Snapshot));
    }

    [Fact]
    public void Migrations_add_only_sqlite_declared_writes_only_the_sqlite_script_and_the_snapshot()
    {
        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(0, r.Code);
        Assert.Equal([Rel(Path.Combine(Sql, "0001_create_catalogue.sql")), Rel(Snapshot)], Lines(r.Out));
        Assert.False(Directory.Exists(PgSql));
        Assert.Equal(new[] { Path.Combine(Sql, "0001_create_catalogue.sql"), Snapshot }.Order(StringComparer.Ordinal),
            Directory.GetFiles(Path.Combine(Model, "migrations"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Migrations_add_again_with_both_dialects_reports_no_schema_changes()
    {
        DeclarePostgres();
        Assert.Equal(0, Run("migrations", "add", Model, "create_catalogue").Code);
        var r = Run("migrations", "add", Model);
        Assert.Equal(0, r.Code);
        Assert.Equal(["no schema changes"], Lines(r.Out));
        Assert.Single(Directory.GetFiles(Sql));
        Assert.Single(Directory.GetFiles(PgSql));
    }

    [Fact]
    public void Migrations_add_after_declaring_postgresql_on_existing_sqlite_scripts_refuses_and_writes_nothing()
    {
        Assert.Equal(0, Run("migrations", "add", Model, "create_catalogue").Code);
        var snapshot = File.ReadAllText(Snapshot);
        DeclarePostgres();
        var before = Directory.GetFiles(Path.Combine(Model, "migrations"), "*", SearchOption.AllDirectories).Order().ToArray();

        var r = Run("migrations", "add", Model);

        Assert.Equal(1, r.Code);
        Assert.Contains("postgresql: 0001_create_catalogue.sql", r.Err);
        Assert.Contains("Regenerate the migrations for all declared dialects", r.Err);
        Assert.Equal("", r.Out);
        Assert.False(Directory.Exists(PgSql));
        Assert.Equal(before, Directory.GetFiles(Path.Combine(Model, "migrations"), "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.Equal(snapshot, File.ReadAllText(Snapshot));
    }

    [Fact]
    public void Migrate_new_database_records_the_script_in_the_journal()
    {
        Run("migrations", "add", Model, "create_catalogue");
        var r = Run("migrate", Model);
        Assert.Equal(0, r.Code);
        Assert.Equal(["applied 0001_create_catalogue.sql"], Lines(r.Out));
        Assert.Equal(["0001_create_catalogue.sql"], Journal(Db));
    }

    [Fact]
    public void Migrate_failing_script_is_not_journalled_and_later_scripts_are_not_applied()
    {
        Run("migrations", "add", Model, "create_catalogue");
        File.WriteAllText(Path.Combine(Sql, "0002_broken.sql"), "CREATE TABLE ok_part (id INTEGER);\nCREATE TABEL nope (id INTEGER);\n");
        File.WriteAllText(Path.Combine(Sql, "0003_later.sql"), "CREATE TABLE later (id INTEGER);\n");
        var r = Run("migrate", Model);
        Assert.Equal(1, r.Code);
        Assert.Contains("migration 0002_broken.sql failed and was rolled back", r.Err);
        Assert.Equal(["0001_create_catalogue.sql"], Journal(Db));
        Assert.DoesNotContain("0003_later.sql", r.Out);
    }

    [Fact]
    public void Migrate_explicit_default_data_source_uses_sqlite()
    {
        DeclarePostgres();
        Run("migrations", "add", Model, "create_catalogue");
        var r = Run("migrate", Model, "--datasource", "default");
        Assert.Equal(0, r.Code);
        Assert.Equal(["0001_create_catalogue.sql"], Journal(Db));
    }

    [Fact]
    public void Migrate_unknown_data_source_name_exits_1_listing_declared_names()
    {
        DeclarePostgres();
        var r = Run("migrate", Model, "--datasource", "staging");
        Assert.Equal(1, r.Code);
        Assert.Contains("data source 'staging' is not declared; declared data sources: default, postgres", r.Err);
        Assert.DoesNotContain("Usage:", r.Err);
        Assert.False(File.Exists(Db));
    }

    [Fact]
    public void Migrate_connection_variable_not_set_exits_1_naming_variable_and_data_source()
    {
        var variable = DeclarePostgres();
        Run("migrations", "add", Model, "create_catalogue");
        var r = Run("migrate", Model, "--datasource", "postgres");
        Assert.Equal(1, r.Code);
        Assert.Contains($"environment variable {variable} for data source 'postgres' is not set", r.Err);
        Assert.Equal("", r.Out);
    }

    [Fact]
    public void Migrate_database_option_on_postgresql_exits_2()
    {
        var variable = DeclarePostgres();
        Environment.SetEnvironmentVariable(variable, "Host=localhost;Port=1;Username=karu;Database=karu");
        var r = Run("migrate", Model, "--datasource", "postgres", "--database", "x.db");
        Assert.Equal(2, r.Code);
        Assert.Contains("--database applies only to sqlite data sources; data source 'postgres' is postgresql", r.Err);
        Assert.False(File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "x.db")));
    }

    [Fact]
    public void Migrate_falls_back_to_KARU_DATASOURCE_and_the_option_wins_over_it()
    {
        var variable = DeclarePostgres();
        Run("migrations", "add", Model, "create_catalogue");
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", "postgres");

        var fromVariable = Run("migrate", Model);
        Assert.Equal(1, fromVariable.Code);
        Assert.Contains($"environment variable {variable} for data source 'postgres' is not set", fromVariable.Err);

        var fromOption = Run("migrate", Model, "--datasource", "default");
        Assert.Equal(0, fromOption.Code);
        Assert.Equal(["0001_create_catalogue.sql"], Journal(Db));

        Environment.SetEnvironmentVariable("KARU_DATASOURCE", "staging");
        var unknown = Run("migrate", Model);
        Assert.Equal(1, unknown.Code);
        Assert.Contains("data source 'staging' is not declared", unknown.Err);
    }

    [Fact]
    public void Migrate_unreachable_server_exits_1_saying_the_data_source_cannot_be_reached()
    {
        var variable = DeclarePostgres();
        Run("migrations", "add", Model, "create_catalogue");
        Environment.SetEnvironmentVariable(variable, "Host=127.0.0.1;Port=1;Username=karu;Database=karu;Timeout=3");
        var r = Run("migrate", Model, "--datasource", "postgres");
        Assert.Equal(1, r.Code);
        Assert.Contains("Data source 'postgres' cannot be reached", r.Err);
        Assert.DoesNotContain("rolled back", r.Err);
        Assert.Equal("", r.Out);
    }

    [Theory]
    [InlineData("--datasource")]
    [InlineData("--database")]
    public void Migrate_option_without_value_exits_2(string option)
    {
        var r = Run("migrate", Model, option);
        Assert.Equal(2, r.Code);
        Assert.Contains("Usage: karu", r.Err);
    }

    [PostgresFact]
    public void Migrate_a_postgresql_database_applies_the_postgresql_script_and_journals_it()
    {
        var variable = DeclarePostgres();
        Assert.Equal(0, Run("migrations", "add", Model, "create_catalogue").Code);
        using var schema = new PgSchema();
        Environment.SetEnvironmentVariable(variable, schema.ConnectionString);

        var first = Run("migrate", Model, "--datasource", "postgres");
        Assert.True(first.Code == 0, first.Err);
        Assert.Equal(["applied 0001_create_catalogue.sql"], Lines(first.Out));
        Assert.Equal(1L, schema.Scalar("SELECT COUNT(*) FROM karu_migrations WHERE name = '0001_create_catalogue.sql'"));
        // Brand, Category, Product and PriceChange: a first migration of the current sample creates all four tables.
        Assert.Equal(4L, schema.Scalar("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name LIKE 'catalogue_%'"));
        Assert.False(File.Exists(Db));

        var second = Run("migrate", Model, "--datasource", "postgres");
        Assert.Equal(0, second.Code);
        Assert.Contains("database is up to date", second.Out);

        // A failing script is rolled back and not journalled on PostgreSQL either.
        File.WriteAllText(Path.Combine(PgSql, "0002_broken.sql"), "CREATE TABLE ok_part (id bigint);\nCREATE TABEL nope (id bigint);\n");
        var broken = Run("migrate", Model, "--datasource", "postgres");
        Assert.Equal(1, broken.Code);
        Assert.Contains("0002_broken.sql", broken.Err);
        Assert.Equal(1L, schema.Scalar("SELECT COUNT(*) FROM karu_migrations"));
        Assert.Equal(0L, schema.Scalar("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'ok_part'"));
    }

    [PostgresFact]
    public void Migrate_postgresql_database_built_from_other_scripts_tells_to_drop_and_recreate()
    {
        var variable = DeclarePostgres();
        Assert.Equal(0, Run("migrations", "add", Model, "create_catalogue").Code);
        using var schema = new PgSchema();
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", "postgres");
        Environment.SetEnvironmentVariable(variable, schema.ConnectionString);
        Assert.Equal(0, Run("migrate", Model).Code);
        File.Move(Path.Combine(PgSql, "0001_create_catalogue.sql"), Path.Combine(PgSql, "0001_other_scripts.sql"));

        var r = Run("migrate", Model);

        Assert.Equal(1, r.Code);
        Assert.DoesNotContain("applied", r.Out);
        Assert.Contains("0001_create_catalogue.sql", r.Err);
        Assert.Contains("karu migrate", r.Err);
        Assert.Contains("drop", r.Err, StringComparison.OrdinalIgnoreCase);
    }
}
