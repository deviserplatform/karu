using System.Diagnostics;
using Karu.Data.Migrations;
using Karu.Data.Sqlite;
using Karu.Model;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

internal static class TestSupport
{
    public static string RepoRoot { get; } = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found above " + AppContext.BaseDirectory);
    }

    private static readonly List<string> TempDirs = [];

    static TestSupport() => AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteTempDirs();

    private static void DeleteTempDirs()
    {
        lock (TempDirs)
            foreach (var dir in TempDirs)
            {
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception) { /* best effort: the OS temp cleanup gets what is left */ }
            }
    }

    /// <summary>Creates a temp folder that is deleted when the test process exits.</summary>
    public static string NewTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "karu-rt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        lock (TempDirs) TempDirs.Add(path);
        return path;
    }

    /// <summary>Copies samples/backoffice (without its data folder) into a new temp folder.</summary>
    public static string CopyBackoffice()
    {
        var target = Path.Combine(NewTempDir(), "backoffice");
        Copy(Path.Combine(RepoRoot, "samples", "backoffice"), target);
        return target;
    }

    /// <summary>Copies tests/Karu.Runtime.Tests/fixtures/&lt;name&gt; into a new temp folder and generates its
    /// migrations there, like `karu migrations add` (generated scripts are never committed).</summary>
    public static string CopyFixture(string name)
    {
        var target = Path.Combine(NewTempDir(), "backoffice");
        Copy(Path.Combine(RepoRoot, "tests", "Karu.Runtime.Tests", "fixtures", name), target);
        GenerateMigrations(target);
        return target;
    }

    private static void GenerateMigrations(string modelFolder)
    {
        var probe = new SqliteProvider(":memory:");
        var build = MetamodelBuilder.Build(modelFolder, new Karu.Model.DialectLimits(probe.Name, probe.Limits.MaxDecimalPrecision));
        Assert.False(build.HasErrors, string.Join(Environment.NewLine, build.Diagnostics));
        var snapshot = ModelSnapshot.From(build.Model!.Entities);
        var dialectDir = Path.Combine(modelFolder, "migrations", probe.Name);
        Directory.CreateDirectory(dialectDir);
        var plan = ScriptWriter.Plan(probe, dialectDir, ModelSnapshot.Empty, snapshot);
        Assert.Empty(plan.Unsupported);
        ScriptWriter.Write(dialectDir, plan.Script!);
        ScriptWriter.WriteSnapshot(Path.Combine(modelFolder, "migrations", ModelSnapshot.FileName), snapshot);
    }

    /// <summary>Runs one SQL statement against the model's database (e.g. to soft-delete a row by hand).</summary>
    public static void Sql(string modelFolder, string sql)
    {
        using var c = new SqliteProvider(DatabaseOf(modelFolder)).Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from))
            if (Path.GetFileName(d) != "data") Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }

    public static string DatabaseOf(string modelFolder) => Path.Combine(modelFolder, "data", "backoffice.db");

    /// <summary>Applies the model's scripts to its database, like `karu migrate`.</summary>
    public static void Migrate(string modelFolder)
    {
        var db = DatabaseOf(modelFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(db)!);
        var provider = new SqliteProvider(db);
        var result = new MigrationRunner(provider).Migrate(Path.Combine(modelFolder, "migrations", "sqlite"));
        Assert.True(result.Succeeded, result.Failure?.Message);
    }

    public static string Git(string folder, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-c", "user.name=t", "-c", "user.email=t@localhost", "-c", "commit.gpgsign=false" }.Concat(args)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {p.StandardError.ReadToEnd()}");
        return output.Trim();
    }

    public static IDisposable SetEnv(params (string Name, string? Value)[] vars)
    {
        var saved = vars.Select(v => (v.Name, Old: Environment.GetEnvironmentVariable(v.Name))).ToList();
        foreach (var (n, v) in vars) Environment.SetEnvironmentVariable(n, v);
        return new Restore(saved);
    }

    private sealed class Restore(List<(string Name, string? Old)> saved) : IDisposable
    {
        public void Dispose() { foreach (var (n, o) in saved) Environment.SetEnvironmentVariable(n, o); }
    }
}

/// <summary>Runtime over a temp copy of the pilot model, migrated, with a fixed model commit.</summary>
public class RuntimeFactory : WebApplicationFactory<Program>
{
    public const string Commit = "0123456789abcdef0123456789abcdef01234567";
    public string ModelFolder { get; }
    public string? WebRoot { get; }

    public RuntimeFactory() : this(null) { }

    /// <param name="fixture">A folder under tests/Karu.Runtime.Tests/fixtures; null for samples/backoffice.</param>
    protected RuntimeFactory(string? webRoot, string? fixture = null)
    {
        ModelFolder = fixture is null ? TestSupport.CopyBackoffice() : TestSupport.CopyFixture(fixture);
        TestSupport.Migrate(ModelFolder);
        WebRoot = webRoot;
        using (TestSupport.SetEnv(
            ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", webRoot), ("KARU_MODEL_COMMIT", Commit)))
        {
            _ = Server; // build now, while the environment is set
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>Runtime over a temp copy of fixtures/catalogue-refs (Product, Brand, Category with references, and queries).</summary>
public sealed class RefsRuntimeFactory() : RuntimeFactory(null, "catalogue-refs");

/// <summary>Runtime that also serves a static web root.</summary>
public sealed class WebRootRuntimeFactory(string webRoot) : RuntimeFactory(webRoot);
