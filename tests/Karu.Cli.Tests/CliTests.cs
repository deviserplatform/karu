using Karu.Cli;

namespace Karu.Cli.Tests;

public sealed class CliTests : IDisposable
{
    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-" + Guid.NewGuid().ToString("N"));
    string Model => Path.Combine(_tmp, "model");

    public CliTests()
    {
        CopyDir(PilotPath(), Model);
        // Never copy generated state from the pilot: tests start from a model without migrations.
        foreach (var d in new[] { "migrations", "data" })
            if (Directory.Exists(Path.Combine(Model, d))) Directory.Delete(Path.Combine(Model, d), true);
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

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
    string Db => Path.Combine(Model, "data", "backoffice.db");
    string Catalogue => Path.Combine(Model, "features", "catalogue", "catalogue.app.yaml");

    [Fact]
    public void Validate_valid_model_exits_0()
    {
        var r = Run("validate", Model);
        Assert.Equal(0, r.Code);
        Assert.Contains("model is valid", r.Out);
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
    public void No_arguments_prints_usage_with_three_commands_exits_2()
    {
        var r = Run();
        Assert.Equal(2, r.Code);
        Assert.Contains("validate <folder>", r.Err);
        Assert.Contains("migrations add <folder> [name]", r.Err);
        Assert.Contains("migrate <folder> [--database <file>]", r.Err);
    }

    [Fact]
    public void Migrations_add_first_migration_for_the_pilot_writes_script_and_snapshot()
    {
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
        // The committed sample migrations are exactly what the generator produces.
        var committed = Path.Combine(PilotPath(), "migrations");
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "sqlite", "0001_create_catalogue.sql")), sql);
        Assert.Equal(File.ReadAllText(Path.Combine(committed, "model-snapshot.json")),
            File.ReadAllText(Path.Combine(Model, "migrations", "model-snapshot.json")));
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
        File.WriteAllText(Catalogue, File.ReadAllText(Catalogue).Replace("\n\n  Brand:", "\n      ean:            { type: string }\n\n  Brand:"));
        Assert.Equal(0, Run("validate", Model).Code);

        var r = Run("migrations", "add", Model, "create_catalogue");
        Assert.Equal(1, r.Code);
        Assert.Contains("Catalogue.Product.ean", r.Err);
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
}
