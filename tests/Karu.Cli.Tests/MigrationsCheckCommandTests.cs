using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-ci-and-governance D2/D3: <c>karu migrations check</c> through <see cref="Program.Run"/> on temp copies of
/// the sample and on a minimal <c>Shop</c> model whose migrations <c>migrations add</c> wrote. Fixture helpers
/// (<see cref="CopySample"/>, <see cref="WriteShop"/>, <see cref="Run"/>, <see cref="Edit"/>) are reusable by later
/// groups in this project.</summary>
[Collection(CliCollection.Name)]
public sealed class MigrationsCheckCommandTests : IDisposable
{
    const string Header = "migrations differ from the model:\n";
    const string AddHint = "  run karu migrations add <folder> to write the migration and snapshot\n";
    const string LastFieldLine = "      premium:        { type: bool, computed: IsPremium, stored: true }\n";
    const string FormatLine = "  migrations/model-snapshot.json is not in the form karu migrations add writes (order or formatting); regenerate it\n";

    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-check-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    readonly string? _database = Environment.GetEnvironmentVariable("KARU_DATABASE");

    public MigrationsCheckCommandTests()
    {
        Directory.CreateDirectory(_tmp);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        Environment.SetEnvironmentVariable("KARU_DATABASE", _database);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    // ---- fixtures (reusable) --------------------------------------------------------------------------------------

    public static string SamplePath()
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

    /// <summary>A copy of the sample with its committed migrations and without <c>data/</c>; deleted in <see cref="Dispose"/>.</summary>
    string CopySample(string name = "sample")
    {
        var copy = Path.Combine(_tmp, name);
        CopyDir(SamplePath(), copy);
        if (Directory.Exists(Path.Combine(copy, "data"))) Directory.Delete(Path.Combine(copy, "data"), true);
        return copy;
    }

    /// <summary>Writes a minimal <c>Shop</c> model (Item: code, name, note; Tag: label) declaring the given data
    /// sources and runs <c>migrations add</c> on it.</summary>
    string WriteShop(string name = "shop", string datasources = "default: { dialect: sqlite, file: data/shop.db }\npostgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }\n")
    {
        var root = Path.Combine(_tmp, name);
        Directory.CreateDirectory(Path.Combine(root, "features", "shop"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nlabel: Shop\nfeatures: [shop]\n");
        File.WriteAllText(ShopModel(root), "entities:\n  Item:\n    fields:\n      code: { type: string, required: true }\n      name: { type: string, required: true }\n      note: { type: string }\n  Tag:\n    fields:\n      label: { type: string, required: true }\n");
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), datasources);
        Assert.Equal(0, Run("migrations", "add", root).Code);
        return root;
    }

    static string ShopModel(string root) => Path.Combine(root, "features", "shop", "shop.app.yaml");

    public static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static void Edit(string file, string from, string to)
    {
        var text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to));
    }

    static string Catalogue(string root) => Path.Combine(root, "features", "catalogue", "catalogue.app.yaml");

    static void AddEan(string root, string declaration = "{ type: string }") =>
        Edit(Catalogue(root), LastFieldLine, LastFieldLine + $"      ean:            {declaration}\n");

    /// <summary>Content hash and timestamp of every file, and every folder name, under <paramref name="root"/>.</summary>
    static List<string> Fingerprint(string root) =>
    [
        .. Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(p =>
            File.Exists(p)
                ? $"{Path.GetRelativePath(root, p)} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))} {File.GetLastWriteTimeUtc(p).Ticks}"
                : $"{Path.GetRelativePath(root, p)}/"),
    ];

    // ---- schema-migrations: check against the model --------------------------------------------------------------

    [Fact]
    public void Sample_is_consistent()
    {
        var r = Run("migrations", "check", SamplePath());
        Assert.Equal((0, "migrations match the model\n", ""), r);
    }

    [Fact]
    public void Field_added_without_a_migration_names_the_field_and_the_command()
    {
        var root = CopySample();
        AddEan(root);
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Equal(Header + "  Catalogue.Product.ean: field added\n" + AddHint, r.Err);
    }

    [Fact]
    public void Field_dropped_without_a_migration_names_the_field()
    {
        var root = WriteShop();
        Edit(ShopModel(root), "      note: { type: string }\n", "");
        var r = Run("migrations", "check", root);
        Assert.Equal((1, ""), (r.Code, r.Out));
        Assert.Equal(Header + "  Shop.Item.note: field removed\n" + AddHint, r.Err);
    }

    [Fact]
    public void Field_renamed_without_a_migration_is_one_line()
    {
        var root = WriteShop();
        Edit(ShopModel(root), "      name: { type: string, required: true }\n", "      title: { type: string, required: true, renamedFrom: name }\n");
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  Shop.Item.title: renamed from name\n" + AddHint, r.Err);
        Assert.DoesNotContain("field added", r.Err);
        Assert.DoesNotContain("field removed", r.Err);
    }

    [Fact]
    public void Field_changed_without_a_migration_names_the_attribute()
    {
        var root = WriteShop();
        Edit(ShopModel(root), "      code: { type: string, required: true }\n", "      code: { type: string }\n");
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  Shop.Item.code: required changed from true to false\n" + AddHint, r.Err);
    }

    [Fact]
    public void Several_differences_are_all_named_although_migrations_add_refuses_the_entity_removal()
    {
        var root = WriteShop();
        File.WriteAllText(ShopModel(root), "entities:\n  Item:\n    fields:\n      code: { type: string, required: true }\n      name: { type: string, required: true }\n      note: { type: string }\n      colour: { type: string }\n");
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  Shop.Item.colour: field added\n  Shop.Tag: entity removed\n" + AddHint, r.Err);
        var add = Run("migrations", "add", root);
        Assert.Equal(1, add.Code); // the refusal the check does not share
        Assert.Contains("Shop.Tag", add.Err);
    }

    [Fact]
    public void Model_errors_are_printed_and_nothing_is_compared()
    {
        var root = WriteShop();
        Edit(ShopModel(root), "      note: { type: string }\n", "      note: { type: bogus }\n");
        var before = Fingerprint(root);
        var r = Run("migrations", "check", root);
        Assert.Equal((1, ""), (r.Code, r.Out));
        Assert.Contains("error KARU", r.Err);
        Assert.EndsWith("model has errors; fix them (see karu validate) first\n", r.Err);
        Assert.DoesNotContain("migrations differ from the model", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    // ---- snapshot format ------------------------------------------------------------------------------------------

    [Fact]
    public void Old_snapshot_format_gives_the_regenerate_message_and_writes_no_file()
    {
        var root = WriteShop();
        var snapshot = Path.Combine(root, "migrations", "model-snapshot.json");
        File.WriteAllText(snapshot, File.ReadAllText(snapshot).Replace("\"formatVersion\": 2", "\"formatVersion\": 1"));
        var before = Fingerprint(root);
        var r = Run("migrations", "check", root);
        Assert.Equal((1, ""), (r.Code, r.Out));
        Assert.Contains("Model snapshot format 1 is not supported (expected 2): regenerate the migrations", r.Err);
        Assert.Contains("recreate the development database", r.Err);
        Assert.Equal(before, Fingerprint(root));
    }

    [Fact]
    public void Invalid_json_names_the_snapshot_file()
    {
        var root = WriteShop();
        File.WriteAllText(Path.Combine(root, "migrations", "model-snapshot.json"), "{ not json");
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Contains("  migrations/model-snapshot.json is not a valid snapshot: ", r.Err);
    }

    [Fact]
    public void Hand_formatted_snapshot_is_not_in_the_generated_form()
    {
        var root = CopySample();
        var snapshot = Path.Combine(root, "migrations", "model-snapshot.json");
        File.WriteAllText(snapshot, File.ReadAllText(snapshot).Replace("\n        { ", "\n            { "));
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + FormatLine, r.Err);
    }

    // ---- scripts by number ----------------------------------------------------------------------------------------

    [Fact]
    public void Postgresql_script_missing_names_dialect_number_and_the_sqlite_script()
    {
        var root = CopySample();
        File.Delete(Path.Combine(root, "migrations", "postgresql", "0004_add_customers.sql"));
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  postgresql: no script numbered 0004 (sqlite: 0004_add_customers.sql; sqlserver: 0004_add_customers.sql)\n", r.Err);
    }

    [Fact]
    public void Same_number_with_different_names_names_both_scripts()
    {
        var root = CopySample();
        var dir = Path.Combine(root, "migrations", "postgresql");
        File.Move(Path.Combine(dir, "0005_add_tax_number.sql"), Path.Combine(dir, "0005_add_vat_number.sql"));
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  0005: sqlite has 0005_add_tax_number.sql, postgresql has 0005_add_vat_number.sql\n", r.Err);
    }

    [Fact]
    public void Duplicate_number_in_one_dialect_is_named()
    {
        var root = CopySample();
        var dir = Path.Combine(root, "migrations", "sqlite");
        File.Copy(Path.Combine(dir, "0005_add_tax_number.sql"), Path.Combine(dir, "0005_other.sql"));
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  sqlite: two scripts numbered 0005: 0005_add_tax_number.sql, 0005_other.sql\n", r.Err);
    }

    [Fact]
    public void Only_one_dialect_declared_passes_with_scripts_only_under_sqlite()
    {
        var root = WriteShop("sqlite-only", "default: { dialect: sqlite, file: data/shop.db }\n");
        Assert.False(Directory.Exists(Path.Combine(root, "migrations", "postgresql")));
        Assert.Equal((0, "migrations match the model\n", ""), Run("migrations", "check", root));
    }

    [Fact]
    public void Folders_of_undeclared_dialects_are_ignored()
    {
        var root = WriteShop("ignored", "default: { dialect: sqlite, file: data/shop.db }\n");
        var stray = Path.Combine(root, "migrations", "postgresql");
        Directory.CreateDirectory(stray);
        File.WriteAllText(Path.Combine(stray, "0009_stray.sql"), "SELECT karu_review('x');\n");
        Assert.Equal((0, "migrations match the model\n", ""), Run("migrations", "check", root));
    }

    [Fact]
    public void Snapshot_with_tables_and_empty_dialect_folders_fails()
    {
        var root = WriteShop();
        foreach (var d in new[] { "sqlite", "postgresql" }) Directory.Delete(Path.Combine(root, "migrations", d), true);
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  the snapshot lists tables but migrations/sqlite/ holds no script\n  the snapshot lists tables but migrations/postgresql/ holds no script\n", r.Err);
    }

    // ---- placeholders ---------------------------------------------------------------------------------------------

    [Fact]
    public void Placeholder_left_in_the_postgresql_script_names_that_script_and_line_only()
    {
        var root = CopySample();
        AddEan(root, "{ type: string, required: true }");
        Assert.Equal(0, Run("migrations", "add", root, "add_ean").Code);
        var sqlite = Path.Combine(root, "migrations", "sqlite", "0006_add_ean.sql");
        var postgres = Path.Combine(root, "migrations", "postgresql", "0006_add_ean.sql");
        var sqlserver = Path.Combine(root, "migrations", "sqlserver", "0006_add_ean.sql");
        const string Call = "karu_review('Catalogue.Product.ean: value for existing rows')";

        var both = Run("migrations", "check", root);
        Assert.Equal(1, both.Code);
        Assert.Equal(Header + "  sqlite/0006_add_ean.sql: karu_review placeholder on line(s) 18; replace each call with SQL\n" +
            "  postgresql/0006_add_ean.sql: karu_review placeholder on line(s) 6; replace each call with SQL\n" +
            "  sqlserver/0006_add_ean.sql: karu_review placeholder on line(s) 7; replace each call with SQL\n", both.Err);

        Edit(sqlite, Call, "'n/a'");
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Equal(Header + "  postgresql/0006_add_ean.sql: karu_review placeholder on line(s) 6; replace each call with SQL\n" +
            "  sqlserver/0006_add_ean.sql: karu_review placeholder on line(s) 7; replace each call with SQL\n", r.Err);
        Assert.DoesNotContain("sqlite/", r.Err);

        // The reviewer replaces the call and keeps the text in a comment: not a call any more.
        Edit(postgres, $"UPDATE \"catalogue_product\" SET \"ean\" = {Call};", $"-- was {Call}\nUPDATE \"catalogue_product\" SET \"ean\" = 'n/a';");
        Assert.Contains("karu_review(", File.ReadAllText(postgres));
        var sqlserverCall = "karu_review(N'Catalogue.Product.ean: value for existing rows')"; // SQL Server writes N'' literals
        Edit(sqlserver, $"UPDATE \"catalogue_product\" SET \"ean\" = {sqlserverCall};", $"-- was {sqlserverCall}\nUPDATE \"catalogue_product\" SET \"ean\" = N'n/a';");
        Assert.Contains("karu_review(", File.ReadAllText(sqlserver));
        Assert.Equal((0, "migrations match the model\n", ""), Run("migrations", "check", root));
    }

    // ---- arguments and writes -------------------------------------------------------------------------------------

    [Fact]
    public void Unexpected_arguments_exit_2_with_the_usage_text()
    {
        foreach (var args in new[]
        {
            new[] { "migrations", "check", SamplePath(), "--database", "x.db" },
            new[] { "migrations", "check", SamplePath(), "extra" },
            new[] { "migrations", "check" },
        })
        {
            var r = Run(args);
            Assert.Equal(2, r.Code);
            Assert.Equal("", r.Out);
            Assert.Contains("migrations check <folder>", r.Err);
            Assert.Contains(Program.Usage, r.Err);
        }
        Assert.False(File.Exists("x.db"));
    }

    [Fact]
    public void Usage_lists_the_command_after_migrations_add_with_the_description_column_aligned()
    {
        var lines = Program.Usage.Split('\n');
        var add = Array.FindIndex(lines, l => l.TrimStart().StartsWith("migrations add <folder>", StringComparison.Ordinal));
        var check = lines[add + 1];
        Assert.Equal("  migrations check <folder>                                   Exit 1 naming each difference between the model, its snapshot and every declared dialect's scripts; writes nothing", check);
        Assert.Equal(lines[add].IndexOf("Write the next", StringComparison.Ordinal), check.IndexOf("Exit 1 naming", StringComparison.Ordinal));
    }

    [Fact]
    public void Failing_check_writes_nothing_and_ignores_the_data_source_selection()
    {
        var root = CopySample();
        AddEan(root);
        File.Delete(Path.Combine(root, "migrations", "postgresql", "0004_add_customers.sql"));
        Assert.False(Directory.Exists(Path.Combine(root, "data")));
        Thread.Sleep(50); // a rewrite would move the timestamps
        var before = Fingerprint(root);

        var plain = Run("migrations", "check", root);
        Assert.Equal(1, plain.Code);
        Assert.Contains("Catalogue.Product.ean: field added", plain.Err);
        Assert.Contains("postgresql: no script numbered 0004", plain.Err);
        Assert.Equal(before, Fingerprint(root));
        Assert.False(Directory.Exists(Path.Combine(root, "data")));
        Assert.Empty(Directory.GetFiles(root, "*.db", SearchOption.AllDirectories));

        Environment.SetEnvironmentVariable("KARU_DATASOURCE", "no-such-source");
        Environment.SetEnvironmentVariable("KARU_DATABASE", Path.Combine(_tmp, "elsewhere.db"));
        var selected = Run("migrations", "check", root);
        Assert.Equal(plain, selected);
        Assert.Equal(before, Fingerprint(root));
        Assert.False(File.Exists(Path.Combine(_tmp, "elsewhere.db")));
        Assert.Empty(Directory.GetFiles(_tmp, "*.db", SearchOption.AllDirectories));
    }

    [Fact]
    public void Passing_check_ignores_an_unknown_data_source_name()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", "no-such-source");
        var root = CopySample();
        var before = Fingerprint(root);
        Assert.Equal((0, "migrations match the model\n", ""), Run("migrations", "check", root));
        Assert.Equal(before, Fingerprint(root));
    }
}
