using Karu.Cli;
using Karu.Data.Sqlite;

namespace Karu.Cli.Tests;

/// <summary>Design D10: <c>karu migrate</c> refuses review placeholders and reports SQLite broken references.</summary>
[Collection(CliCollection.Name)]
public sealed class MigrateReviewTests : IDisposable
{
    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-review-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    string Model => Path.Combine(_tmp, "model");
    string Sql => Path.Combine(Model, "migrations", "sqlite");
    string Db => Path.Combine(Model, "data", "backoffice.db");

    public MigrateReviewTests()
    {
        CopyDir(PilotPath(), Model);
        SampleApprovals.RemoveScenarios(Model); // Migration fixtures deliberately alter declarations independently of sample cases.
        foreach (var d in new[] { "migrations", "data" })
            if (Directory.Exists(Path.Combine(Model, d))) Directory.Delete(Path.Combine(Model, d), true);
        File.WriteAllText(Path.Combine(Model, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/backoffice.db }\n");
        File.Delete(Path.Combine(Model, "features", "catalogue", "BrandSummary.postgresql.sql")); // add-sql-queries: no KARU604 for an undeclared dialect
        File.Delete(Path.Combine(Model, "features", "catalogue", "BrandSummary.sqlserver.sql")); // no KARU604 for an undeclared dialect
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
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

    static List<string> Journal(string dbFile)
    {
        using var c = new SqliteProvider(dbFile).Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name FROM karu_migrations ORDER BY name";
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    [Fact]
    public void Migrate_with_a_placeholder_left_exits_1_naming_script_and_line_and_applies_nothing()
    {
        Assert.Equal(0, Run("migrations", "add", Model, "create_catalogue").Code);
        File.WriteAllText(Path.Combine(Sql, "0002_alter_product.sql"),
            string.Concat(Enumerable.Range(1, 8).Select(n => $"-- line {n}\n")) +
            "UPDATE \"catalogue_product\" SET \"name\" = karu_review('Catalogue.Product.name: value for existing rows');\n");

        var r = Run("migrate", Model);

        Assert.Equal(1, r.Code);
        Assert.DoesNotContain("applied", r.Out);
        Assert.Equal("Migration 0002_alter_product.sql still has review placeholders on line 9: replace each karu_review(...) " +
            "call with SQL, then run `karu migrate` again." + Environment.NewLine, r.Err);
        Assert.Empty(Journal(Db));
    }

    [Fact]
    public void Migrate_with_a_placeholder_only_in_a_comment_applies_the_script()
    {
        Assert.Equal(0, Run("migrations", "add", Model, "create_catalogue").Code);
        File.WriteAllText(Path.Combine(Sql, "0002_reviewed.sql"), "-- karu_review('x') replaced\nSELECT 1;\n");

        var r = Run("migrate", Model);

        Assert.Equal(0, r.Code);
        Assert.Contains("applied 0002_reviewed.sql", r.Out);
        Assert.Equal(["0001_create_catalogue.sql", "0002_reviewed.sql"], Journal(Db));
    }

    [Fact]
    public void Migrate_script_breaking_a_reference_exits_1_naming_script_and_table()
    {
        Assert.Equal(0, Run("migrations", "add", Model, "create_catalogue").Code);
        File.WriteAllText(Path.Combine(Sql, "0002_bad_product.sql"),
            "INSERT INTO \"catalogue_category\" (\"id\", \"name\") VALUES (1, 'Audio');\n" +
            "INSERT INTO \"catalogue_product\" (\"id\", \"sku\", \"name\", \"brand_id\", \"category_id\", \"price\", \"warranty_months\", \"status\")\n" +
            "  VALUES (1, 'S1', 'Orphan', 999, 1, 1.0, 0, 'Draft');\n");

        var r = Run("migrate", Model);

        Assert.Equal(1, r.Code);
        Assert.Equal(["applied 0001_create_catalogue.sql"],
            r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Equal("migration 0002_bad_product.sql failed and was rolled back: references without a target in " +
            "catalogue_product (row 1)" + Environment.NewLine, r.Err);
        Assert.Equal(["0001_create_catalogue.sql"], Journal(Db));
    }
}
