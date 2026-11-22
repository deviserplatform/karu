using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

public class RuntimeHostTests
{
    private static RuntimeStartupException Fails(string model, int code)
    {
        using var env = TestSupport.SetEnv(("KARU_MODEL_COMMIT", "test"));
        var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model), TestSupport.Development()));
        Assert.Equal(code, ex.ExitCode);
        return ex;
    }

    [Fact]
    public void Invalid_model_exits_with_2_and_lists_diagnostics()
    {
        var model = TestSupport.CopyBackoffice();
        var file = Path.Combine(model, "features", "catalogue", "catalogue.app.yaml");
        File.WriteAllText(file, File.ReadAllText(file).Replace("type: decimal", "type: banana"));
        var ex = Fails(model, 2);
        Assert.Contains(ex.Messages, m => m.Contains("catalogue.app.yaml"));
    }

    [Fact]
    public void Missing_model_folder_exits_with_2() => Fails(Path.Combine(TestSupport.NewTempDir(), "nope"), 2);

    [Fact]
    public void Missing_database_exits_with_3()
    {
        var ex = Fails(TestSupport.CopyBackoffice(), 3);
        Assert.Contains(ex.Messages, m => m.Contains("karu migrate"));
    }

    [Fact]
    public void Unapplied_script_exits_with_3()
    {
        var model = TestSupport.CopyBackoffice();
        TestSupport.Migrate(model);
        File.WriteAllText(Path.Combine(model, "migrations", "sqlite", "0002_extra.sql"), "-- extra\nCREATE TABLE extra (id INTEGER);\n");
        var ex = Fails(model, 3);
        Assert.Contains(ex.Messages, m => m.Contains("0002_extra.sql") && m.Contains("not been applied"));
    }

    [Fact]
    public void Model_changed_without_migration_exits_with_3()
    {
        var model = TestSupport.CopyBackoffice();
        TestSupport.Migrate(model);
        var file = Path.Combine(model, "features", "catalogue", "catalogue.app.yaml");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\nqueries:",
            "\n  Supplier:\n    fields:\n      name: { type: string, required: true, max: 100 }\n\nqueries:"));
        var ex = Fails(model, 3);
        Assert.Contains(ex.Messages, m => m.Contains("model-snapshot.json"));
    }

    [Fact]
    public void Edited_applied_script_exits_with_3()
    {
        var model = TestSupport.CopyBackoffice();
        TestSupport.Migrate(model);
        File.AppendAllText(Path.Combine(model, "migrations", "sqlite", "0001_create_catalogue.sql"), "-- tampered\n");
        var ex = Fails(model, 3);
        Assert.Contains(ex.Messages, m => m.Contains("0001_create_catalogue.sql") && m.Contains("changed"));
    }

    [Fact]
    public void Database_built_from_other_scripts_exits_with_3()
    {
        var model = TestSupport.CopyBackoffice();
        TestSupport.Migrate(model);
        var sql = Path.Combine(model, "migrations", "sqlite");
        var journalled = Path.GetFileName(Directory.GetFiles(sql, "*.sql").Order(StringComparer.Ordinal).First());
        File.Move(Path.Combine(sql, journalled), Path.Combine(sql, "0001_other_scripts.sql"));
        var ex = Fails(model, 3);
        Assert.Contains(ex.Messages, m => m.Contains(journalled)
            && m.Contains("this database was built from other migration scripts")
            && m.Contains($"delete {TestSupport.DatabaseOf(model)} and run `karu migrate`"));
    }

    [Fact]
    public void Valid_start_logs_model_commit_and_dialect_once()
    {
        var model = TestSupport.CopyBackoffice();
        TestSupport.Migrate(model);
        var logs = new CapturingLoggerProvider();
        using var env = TestSupport.SetEnv(("KARU_MODEL_COMMIT", "abc123"));
        using var app = RuntimeHost.Build(new RuntimeOptions(model), TestSupport.Development(), b => b.AddProvider(logs));
        var lines = logs.Messages.Where(m => m.Contains("commit abc123")).ToList();
        var line = Assert.Single(lines);
        Assert.Contains("backoffice", line);
        Assert.Contains("dialect sqlite", line);
    }

    [Fact]
    public void Options_parse_arguments_then_environment()
    {
        var o = RuntimeOptions.Parse(["--model", "m", "--web-root=w", "--urls", "http://localhost:1"], n => n == "KARU_DATABASE" ? "d.db" : n == "KARU_MODEL" ? "ignored" : null);
        Assert.Equal(new RuntimeOptions("m", "d.db", "w"), o);
        Assert.Equal(2, Assert.Throws<RuntimeStartupException>(() => RuntimeOptions.Parse([], _ => null)).ExitCode);
        Assert.Equal(2, Assert.Throws<RuntimeStartupException>(() => RuntimeOptions.Parse(["--model"], _ => null)).ExitCode);
    }

    [Fact]
    public void Bundle_web_folder_beside_bin_is_the_default_web_root_and_options_win()
    {
        var bundle = Path.Combine(Path.GetTempPath(), "karu-bundle-" + Guid.NewGuid().ToString("N"));
        var bin = Path.Combine(bundle, "bin");
        var web = Path.Combine(bundle, "web");
        Directory.CreateDirectory(bin);
        Directory.CreateDirectory(web);
        try
        {
            // A web folder without index.html is not a web app.
            Assert.Null(RuntimeOptions.Parse(["--model", "m"], _ => null, bin).WebRoot);

            File.WriteAllText(Path.Combine(web, "index.html"), "<!doctype html>");
            Assert.Equal(web, RuntimeOptions.Parse(["--model", "m"], _ => null, bin).WebRoot);
            Assert.Equal(web, RuntimeOptions.Parse(["--model", "m"], _ => null, bin + Path.DirectorySeparatorChar).WebRoot);
            Assert.Equal("w", RuntimeOptions.Parse(["--model", "m", "--web-root", "w"], _ => null, bin).WebRoot);
            Assert.Equal("e", RuntimeOptions.Parse(["--model", "m"], n => n == "KARU_WEB_ROOT" ? "e" : null, bin).WebRoot);
            Assert.Null(RuntimeOptions.Parse(["--model", "m"], _ => null).WebRoot);
        }
        finally
        {
            Directory.Delete(bundle, recursive: true);
        }
    }

    [Fact]
    public void Version_is_requested_only_by_a_lone_flag()
    {
        Assert.True(RuntimeOptions.IsVersionRequest(["--version"]));
        Assert.False(RuntimeOptions.IsVersionRequest([]));
        Assert.False(RuntimeOptions.IsVersionRequest(["--model", "m", "--version"]));
        Assert.Matches(@"^\d+\.\d+\.\d+", RuntimeOptions.Version);
    }
}
