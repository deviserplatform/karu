using System.Security.Cryptography;
using Karu.Data.Sqlite;

namespace Karu.Cli.Tests;

/// <summary><c>karu db import</c> (add-db-import 3.2 to 3.4; model-import spec): runs through <see cref="Program.Run"/> on
/// temp starter folders whose SQLite database is built in the test.</summary>
[Collection(CliCollection.Name)]
public sealed class DbImportCommandTests : IDisposable
{
    private const string Secret = "s3cr3t-import";

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-dbimport-" + Guid.NewGuid().ToString("N"));
    private readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");

    public DbImportCommandTests()
    {
        Directory.CreateDirectory(_tmp);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private const string Schema = """
        CREATE TABLE Customers (CustomerID INTEGER PRIMARY KEY, CompanyName VARCHAR(40) NOT NULL, City TEXT);
        CREATE TABLE order_items (id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES Orders(OrderID), quantity INTEGER NOT NULL);
        CREATE TABLE Orders (OrderID INTEGER PRIMARY KEY, CustomerID INTEGER NOT NULL REFERENCES Customers(CustomerID), Total DECIMAL(10,2));
        """;

    private const string StarterDataSources =
        "default: { dialect: sqlite, file: data/app.db }\n" +
        "postgres: { dialect: postgresql, connectionEnv: KARU_IMPORT_PG }\n";

    /// <summary>A starter folder: <c>features: []</c>, two data sources, a SQLite database holding <see cref="Schema"/>.</summary>
    private string Starter(string app = "schemaVersion: 1\nname: starter\nfeatures: []\n", bool database = true)
    {
        var root = Path.Combine(_tmp, "starter-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        File.WriteAllText(Path.Combine(root, "app.yaml"), app);
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), StarterDataSources);
        if (database)
        {
            Directory.CreateDirectory(Path.Combine(root, "data"));
            using var c = new SqliteProvider(Path.Combine(root, "data", "app.db")).Connections.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = Schema;
            cmd.ExecuteNonQuery();
        }
        return root;
    }

    private static (int Code, string Out, string Err) Run(Func<string, string?>? env, params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        // Program.Run reads the process environment; a lookup is passed to the db command itself.
        var code = env is null ? Program.Run(args, o, e) : DbCommand.Run(args[1..], o, e, env);
        return (code, o.ToString().Replace("\r\n", "\n"), e.ToString().Replace("\r\n", "\n"));
    }

    private static (int Code, string Out, string Err) Run(params string[] args) => Run(null, args);

    /// <summary>Every file of the folder with the SHA-256 of its bytes, in a stable order.</summary>
    private static string Fingerprint(string root) => string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal)
        .Select(f => Path.GetRelativePath(root, f) + " " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    private static string Text(string root, string relative) => File.ReadAllText(Path.Combine(root, relative)).Replace("\r\n", "\n");

    // ---- usage (3.2) ----

    [Theory]
    [InlineData("db", "scaffold", "x")]
    [InlineData("db")]
    public void Unknown_or_missing_subcommand(params string[] args)
    {
        var r = Run(args);
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.StartsWith("db needs a subcommand: verify or import\n", r.Err);
        Assert.Contains("Usage: karu <command>", r.Err);
    }

    [Fact]
    public void Missing_data_source_option_exits_2_and_writes_nothing()
    {
        var root = Starter();
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--feature", "sales");
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.StartsWith("db import needs --datasource <name>\n", r.Err);
        Assert.Contains("db import <folder> --datasource <name> --feature <name> [--schema <s>] [--tables <glob>]... [--dry-run] [--force]", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void Missing_feature_option_exits_2_without_connecting()
    {
        // No database file: a command that went on to connect would say so.
        var root = Starter(database: false);
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default");
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.StartsWith("db import needs --feature <name>\n", r.Err);
        Assert.DoesNotContain("does not exist", r.Err);
        Assert.Equal(before, Fingerprint(root));
        Assert.False(Directory.Exists(Path.Combine(root, "data")));
    }

    [Theory]
    [InlineData("--datasource")]
    [InlineData("--feature")]
    [InlineData("--schema")]
    [InlineData("--tables")]
    public void An_option_without_a_value_exits_2(string option)
    {
        var r = Run("db", "import", "x", option);
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("Usage: karu <command>", r.Err);
    }

    [Theory]
    [InlineData("--datasource", "a", "--datasource", "b")]
    [InlineData("--feature", "a", "--feature", "b")]
    [InlineData("--schema", "a", "--schema", "b")]
    [InlineData("--bogus")]
    [InlineData("second-folder")]
    public void Repeated_or_unknown_options_exit_2(params string[] extra)
    {
        var root = Starter();
        var r = Run(["db", "import", root, "--datasource", "default", "--feature", "sales", .. extra]);
        // the repeated option may be one of the required ones; every combination is a usage error either way
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("Usage: karu <command>", r.Err);
        Assert.False(File.Exists(Path.Combine(root, "infra", "storage", "sales.yaml")));
    }

    [Fact]
    public void No_folder_exits_2()
    {
        var r = Run("db", "import", "--datasource", "default", "--feature", "sales");
        Assert.Equal(2, r.Code);
        Assert.StartsWith("db import needs a model folder\n", r.Err);
    }

    [Theory]
    [InlineData("Sales_Data")]
    [InlineData("Sales")]
    [InlineData("1sales")]
    [InlineData("sales--x")]
    [InlineData("sales-")]
    public void Invalid_feature_name_exits_2(string feature)
    {
        var root = Starter();
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", feature);
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains($"feature name '{feature}' must be a lowercase folder name", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    private string SqlServerStarter(string dataSources = "default: { dialect: sqlite, file: data/app.db }\nmssql: { dialect: sqlserver, connectionEnv: KARU_IMPORT_MSSQL }\n")
    {
        var root = Starter(database: false);
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), dataSources);
        return root;
    }

    [Fact]
    public void Schema_on_SQL_Server_is_accepted_and_reaches_the_connection()
    {
        // SQLite refuses --schema with exit 2 before connecting; SQL Server goes on to connect (nothing listens on port 1).
        var root = SqlServerStarter();
        var before = Fingerprint(root);
        var r = Run(k => k == "KARU_IMPORT_MSSQL" ? $"Server=localhost,1;User Id=u;Password={Secret};Database=d;Encrypt=False;Connect Timeout=1" : null,
            "db", "import", root, "--datasource", "mssql", "--feature", "sales", "--schema", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Equal("Data source 'mssql' cannot be reached.\n", r.Err);
        Assert.DoesNotContain("SQLite has no schemas", r.Err);
        Assert.DoesNotContain(Secret, r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void Schema_on_SQLite_exits_2()
    {
        var root = Starter();
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--schema", "sales");
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("SQLite has no schemas", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void Undeclared_data_source_exits_1_and_lists_the_declared_ones()
    {
        var root = Starter();
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "legacy", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Equal("data source 'legacy' is not declared; declared data sources: default, postgres\n", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void A_model_with_errors_exits_1()
    {
        var root = Starter("not: [valid");
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.EndsWith("model has errors; fix them (see karu validate) first\n", r.Err);
    }

    // Review finding 3: a failure that is not a driver exception (here the SQLite reader's int.Parse overflowing on a
    // declared precision) is reported with the fixed message, not as an unhandled exception.
    [Fact]
    public void Any_failure_while_reading_the_schema_prints_only_the_fixed_message()
    {
        var root = Starter();
        using (var c = new SqliteProvider(Path.Combine(root, "data", "app.db")).Connections.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE odd (id INTEGER PRIMARY KEY, amount DECIMAL(99999999999,2));";
            cmd.ExecuteNonQuery();
        }
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("The schema could not be read from data source 'default'.\n", r.Err);
        Assert.Equal("", r.Out);
        Assert.Equal(before, Fingerprint(root));
    }

    // Review finding 1, through the real SQLite reader: affinity gives these numeric or integer families, but the
    // columns keep text, so the import ignores them and the result still verifies.
    [Fact]
    public void Sqlite_columns_that_hold_text_despite_numeric_affinity_are_ignored()
    {
        var root = Starter();
        using (var c = new SqliteProvider(Path.Combine(root, "data", "app.db")).Connections.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE events (event_id INTEGER PRIMARY KEY, at DATETIME2, place POINT, price MONEY);";
            cmd.ExecuteNonQuery();
        }
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--tables", "events");
        Assert.Equal(0, r.Code);
        Assert.Contains("warning: events.at: column 'at' has type 'DATETIME2', which is not supported; it is ignored\n", r.Out);
        Assert.Contains("warning: events.place: column 'place' has type 'POINT', which is not supported; it is ignored\n", r.Out);
        Assert.Contains("    ignore: [at, place]\n", Text(root, "infra/storage/sales.yaml"));
        Assert.Contains("      price: { type: decimal, precision: 15, scale: 2 }\n", Text(root, "features/sales/sales.app.yaml"));
        Assert.Equal(0, Run("db", "verify", root).Code);
    }

    [Fact]
    public void A_missing_database_file_exits_1_without_creating_it()
    {
        var root = Starter(database: false);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Contains("does not exist", r.Err);
        Assert.False(Directory.Exists(Path.Combine(root, "data")));
    }

    // ---- selection (3.2) ----

    [Fact]
    public void Empty_starter_model_gets_the_feature()
    {
        var root = Starter();
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Err);
        Assert.Equal(
            "wrote features/sales/sales.app.yaml\n" +
            "wrote infra/storage/sales.yaml\n" +
            "wrote app.yaml\n" +
            "imported 3 of 3 tables and views into feature sales\n", r.Out);
        Assert.Equal("schemaVersion: 1\nname: starter\nfeatures: [sales]\n", Text(root, "app.yaml"));
        Assert.Contains("Customers:", Text(root, "features/sales/sales.app.yaml"));
        Assert.Contains("dialect: sqlite", Text(root, "infra/storage/sales.yaml"));
        // the result is a working model
        Assert.Equal(0, Run("db", "verify", root).Code);
        Assert.Equal(0, Run("fmt", "--check", root).Code);
        Assert.Equal(0, Run("validate", root).Code);
    }

    [Fact]
    public void The_data_source_comes_from_the_option_not_from_KARU_DATASOURCE()
    {
        var root = Starter();
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", "postgres");
        Assert.Equal(0, Run("db", "import", root, "--datasource", "default", "--feature", "sales").Code);
    }

    [Fact]
    public void Table_globs_select_tables_and_views()
    {
        var root = Starter();
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--tables", "order*", "--tables", "Orders");
        Assert.Equal(0, r.Code);
        Assert.EndsWith("imported 2 of 3 tables and views into feature sales\n", r.Out);
        var app = Text(root, "features/sales/sales.app.yaml");
        Assert.Contains("Orders:", app);
        Assert.Contains("OrderItems:", app);
        Assert.DoesNotContain("Customers:", app);
    }

    [Fact]
    public void Nothing_matched_exits_1_and_writes_nothing()
    {
        var root = Starter();
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--tables", "invoice*");
        Assert.Equal(1, r.Code);
        Assert.Equal("warning: invoice*: no table or view matches this pattern\n", r.Out);
        Assert.Equal("no table or view was selected from data source 'default'\n", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void A_glob_that_matches_nothing_is_a_warning_when_others_match()
    {
        var root = Starter();
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--tables", "invoice*", "--tables", "Customers");
        Assert.Equal(0, r.Code);
        Assert.StartsWith("warning: invoice*: no table or view matches this pattern\nwrote features/sales/sales.app.yaml\n", r.Out);
        Assert.EndsWith("imported 1 of 3 tables and views into feature sales\n", r.Out);
    }

    // ---- writing (3.3) ----

    [Fact]
    public void An_existing_feature_file_is_refused_and_the_folder_stays_identical()
    {
        var root = Starter();
        Directory.CreateDirectory(Path.Combine(root, "features", "sales"));
        File.WriteAllText(Path.Combine(root, "features", "sales", "sales.app.yaml"), "entities: {}\n");
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Equal("features/sales/sales.app.yaml already exists; use --force to overwrite it\n", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void An_existing_storage_file_is_named_and_the_folder_stays_identical()
    {
        // A storage file of a feature that app.yaml does not list is a model error itself, which the command reports first.
        var root = Starter();
        Directory.CreateDirectory(Path.Combine(root, "infra", "storage"));
        File.WriteAllText(Path.Combine(root, "infra", "storage", "sales.yaml"), "dialect: sqlite\nentities: {}\n");
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("infra/storage/sales.yaml", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void Both_existing_files_are_named()
    {
        var root = Starter();
        Assert.Equal(0, Run("db", "import", root, "--datasource", "default", "--feature", "sales").Code);
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal(
            "features/sales/sales.app.yaml already exists; use --force to overwrite it\n" +
            "infra/storage/sales.yaml already exists; use --force to overwrite it\n", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void The_refusal_comes_before_the_database_is_read()
    {
        // An existing file and an unreachable database: the refusal wins.
        var root = Starter(database: false);
        Directory.CreateDirectory(Path.Combine(root, "features", "sales"));
        File.WriteAllText(Path.Combine(root, "features", "sales", "sales.app.yaml"), "entities: {}\n");
        var r = Run(k => k == "KARU_IMPORT_PG" ? "Host=localhost;Port=1;Username=u;Password=" + Secret + ";Database=d" : null,
            "db", "import", root, "--datasource", "postgres", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Contains("features/sales/sales.app.yaml already exists", r.Err);
        Assert.DoesNotContain("cannot be reached", r.Err);
    }

    [Fact]
    public void Force_overwrites_both_feature_files()
    {
        var root = Starter();
        Assert.Equal(0, Run("db", "import", root, "--datasource", "default", "--feature", "sales").Code);
        var first = Fingerprint(root);
        File.WriteAllText(Path.Combine(root, "features", "sales", "sales.app.yaml"), "entities: {}\n");
        File.WriteAllText(Path.Combine(root, "infra", "storage", "sales.yaml"), "dialect: sqlite\nentities: {}\n");

        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--force");
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Err);
        // app.yaml already lists the feature, so it is neither rewritten nor reported
        Assert.Equal(
            "wrote features/sales/sales.app.yaml\n" +
            "wrote infra/storage/sales.yaml\n" +
            "imported 3 of 3 tables and views into feature sales\n", r.Out);
        Assert.Equal(first, Fingerprint(root));
    }

    [Fact]
    public void A_generated_model_that_fails_to_build_writes_nothing_and_removes_the_temp_copy()
    {
        var root = Starter("schemaVersion: 1\nname: starter\nfeatures: []\ntypes:\n  Customers: { type: string }\n");
        var before = Fingerprint(root);
        var temp = () => Directory.GetDirectories(Path.GetTempPath(), "karu-import-*").Order(StringComparer.Ordinal).ToList();
        var copies = temp();
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("features/sales/sales.app.yaml:", r.Err);
        Assert.Contains("KARU331", r.Err);
        Assert.Contains("Customers", r.Err);
        Assert.Equal(before, Fingerprint(root));
        Assert.Equal(copies, temp());
        Assert.DoesNotContain("karu-import-", r.Err);
    }

    [Fact]
    public void Dry_run_prints_the_files_and_leaves_the_folder_identical()
    {
        var root = Starter();
        var before = Fingerprint(root);
        var temp = () => Directory.GetDirectories(Path.GetTempPath(), "karu-import-*").Order(StringComparer.Ordinal).ToList();
        var copies = temp();
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--dry-run");
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Err);
        Assert.Equal(before, Fingerprint(root));
        Assert.Equal(copies, temp());
        Assert.DoesNotContain("wrote ", r.Out);
        Assert.DoesNotContain("imported ", r.Out);

        var app = r.Out.IndexOf("--- features/sales/sales.app.yaml\n", StringComparison.Ordinal);
        var storage = r.Out.IndexOf("--- infra/storage/sales.yaml\n", StringComparison.Ordinal);
        var manifest = r.Out.IndexOf("--- app.yaml\n", StringComparison.Ordinal);
        Assert.True(app >= 0 && app < storage && storage < manifest, r.Out);

        // the printed text is what a real run writes
        var real = Starter();
        Assert.Equal(0, Run("db", "import", real, "--datasource", "default", "--feature", "sales").Code);
        var expected = "--- features/sales/sales.app.yaml\n" + Text(real, "features/sales/sales.app.yaml")
            + "--- infra/storage/sales.yaml\n" + Text(real, "infra/storage/sales.yaml")
            + "--- app.yaml\n" + Text(real, "app.yaml");
        Assert.Equal(expected, r.Out[app..]);
    }

    [Fact]
    public void Dry_run_still_refuses_existing_files()
    {
        var root = Starter();
        Assert.Equal(0, Run("db", "import", root, "--datasource", "default", "--feature", "sales").Code);
        var before = Fingerprint(root);
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales", "--dry-run");
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void Diagnostics_are_printed_before_the_wrote_lines()
    {
        var root = Starter();
        using (var c = new SqliteProvider(Path.Combine(root, "data", "app.db")).Connections.Open())
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE blobs (id INTEGER PRIMARY KEY, payload BLOB)";
            cmd.ExecuteNonQuery();
        }
        var r = Run("db", "import", root, "--datasource", "default", "--feature", "sales");
        Assert.Equal(0, r.Code);
        var lines = r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var warning = Array.FindIndex(lines, l => l.StartsWith("warning: blobs.payload:", StringComparison.Ordinal));
        Assert.True(warning >= 0, r.Out);
        Assert.True(warning < Array.FindIndex(lines, l => l.StartsWith("wrote ", StringComparison.Ordinal)));
        Assert.Equal("imported 4 of 4 tables and views into feature sales", lines[^1]);
    }

    // ---- secrets (3.4) ----

    [Fact]
    public void An_unreachable_server_is_named_without_the_connection_string()
    {
        var root = Starter();
        var before = Fingerprint(root);
        var r = Run(k => k == "KARU_IMPORT_PG" ? "Host=localhost;Port=1;Username=u;Password=" + Secret + ";Database=d" : null,
            "db", "import", root, "--datasource", "postgres", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("Data source 'postgres' cannot be reached.\n", r.Err);
        Assert.Equal("", r.Out);
        foreach (var text in new[] { r.Out, r.Err })
        {
            Assert.DoesNotContain(Secret, text);
            Assert.DoesNotContain("Port=1", text);
            Assert.DoesNotContain("Username=u", text);
            Assert.DoesNotContain("localhost", text);
        }
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void A_data_source_variable_that_is_unset_exits_1()
    {
        var root = Starter();
        var r = Run(k => null, "db", "import", root, "--datasource", "postgres", "--feature", "sales");
        Assert.Equal(1, r.Code);
        Assert.Equal("environment variable KARU_IMPORT_PG for data source 'postgres' is not set\n", r.Err);
    }
}
