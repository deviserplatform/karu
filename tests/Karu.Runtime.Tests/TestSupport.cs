using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Karu.Data.Migrations;
using Karu.Data.PostgreSql;
using Karu.Data.Providers;
using Karu.Data.Sqlite;
using Karu.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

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

    /// <summary>Runtime arguments for a copy of samples/backoffice: its <c>infra/identity.yaml</c> declares
    /// <c>devIdentity</c>, which the runtime refuses outside Development (design D5).</summary>
    public static string[] Development(params string[] args) => ["--environment", "Development", .. args];

    /// <summary>The dev user the sample-based tests act as by default: roles Manager and Sales, so it may read, create and
    /// update every catalogue entity and run the Product commands, but delete nothing.</summary>
    public const string Manager = "manager.dev";

    /// <summary>Signs <paramref name="user"/> in through <c>POST /api/session</c>; the client's cookie container keeps
    /// the <c>karu_dev_user</c> cookie for its later requests. Returns the client.</summary>
    public static async Task<HttpClient> SignIn(HttpClient client, string user = Manager)
    {
        using var r = await client.PostAsJsonAsync("/api/session", new { user });
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"sign in as {user}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return client;
    }

    /// <summary>The sample's ProductApproval (add-approvals-engine group 15): finds the signed-in client's pending
    /// assignment on Product <paramref name="productId"/> and decides that one step through the decision API.
    /// A later step may still be pending. Returns the request ID.</summary>
    public static async Task<long> Decide(HttpClient client, long productId, string decision = "Approved", string comment = "")
    {
        using var list = await client.GetAsync("/api/approvals/pending?size=100");
        var page = await list.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.True(list.StatusCode == HttpStatusCode.OK, page.GetRawText());
        var item = page.GetProperty("items").EnumerateArray().Single(i =>
            i.GetProperty("entity").GetString() == "Catalogue.Product" && i.GetProperty("recordId").GetInt64() == productId);
        using var r = await client.PostAsJsonAsync($"/api/approvals/{item.GetProperty("assignmentId").GetInt64()}/decision", new { decision, comment });
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"decide {productId}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return item.GetProperty("requestId").GetInt64();
    }

    /// <summary>Copies samples/backoffice (without its data folder) into a new temp folder.</summary>
    public static string CopyBackoffice()
    {
        var target = Path.Combine(NewTempDir(), "backoffice");
        Copy(Path.Combine(RepoRoot, "samples", "backoffice"), target);
        RemoveScenarios(target);
        return target;
    }

    // Runtime consumers exercise API behavior; executable cases belong to the scenario runner tests.
    // Remove them before consumers alter declarations or rewind migrations.
    internal static void RemoveScenarios(string model)
    {
        foreach (var file in Directory.GetFiles(model, "*.scenarios.yaml", SearchOption.AllDirectories)) File.Delete(file);
    }

    /// <summary>A copy of samples/backoffice as of its third migration: without the customers feature that
    /// add-children-and-value-objects D12 added (its folder, the <c>app.yaml</c> entry, the 0004 and 0005 scripts and the
    /// snapshot entries), so tests that generate further migrations from a copy keep their numbering and goldens.</summary>
    public static string CopyBackofficeAt0003()
    {
        var target = CopyBackoffice();
        var app = Path.Combine(target, "app.yaml");
        var yaml = File.ReadAllText(app);
        Assert.Contains("features: [catalogue, customers]", yaml);
        File.WriteAllText(app, yaml.Replace("features: [catalogue, customers]", "features: [catalogue]"));
        Directory.Delete(Path.Combine(target, "features", "customers"), true);
        // add-connector-ports D14: the binding of Customers.TaxRegistry and its adapter project go with the feature.
        File.Delete(Path.Combine(target, "infra", "connectors.yaml"));
        foreach (var e in new[] { "Customers.Extensions", "Customers.Extensions.Tests" })
            if (Directory.Exists(Path.Combine(target, "extensions", e))) Directory.Delete(Path.Combine(target, "extensions", e), true);
        var migrations = Path.Combine(target, "migrations");
        foreach (var f in Directory.GetFiles(migrations, "0004_*.sql", SearchOption.AllDirectories)
                     .Concat(Directory.GetFiles(migrations, "0005_*.sql", SearchOption.AllDirectories))) File.Delete(f);
        var snapshotFile = Path.Combine(migrations, "model-snapshot.json");
        var snapshot = File.ReadAllText(snapshotFile);
        var from = snapshot.IndexOf(",\n    {\n      \"entity\": \"Customers.Customer\"", StringComparison.Ordinal);
        var to = snapshot.LastIndexOf("\n  ]", StringComparison.Ordinal);
        Assert.True(from > 0 && to > from, "the snapshot ends with the customers entities");
        File.WriteAllText(snapshotFile, snapshot[..from] + snapshot[to..]);
        return target;
    }

    /// <summary>Copies tests/Karu.Runtime.Tests/fixtures/&lt;name&gt; into a new temp folder, lets <paramref name="prepare"/>
    /// edit the copy, and generates its migrations there for every declared dialect, like `karu migrations add`
    /// (generated scripts are never committed). A fixture that ships its own <c>migrations</c> folder (a copy of the
    /// sample, such as catalogue-ui) keeps those scripts and gets none generated.</summary>
    public static string CopyFixture(string name, Action<string>? prepare = null)
    {
        var target = Path.Combine(NewTempDir(), "backoffice");
        Copy(Path.Combine(RepoRoot, "tests", "Karu.Runtime.Tests", "fixtures", name), target);
        RemoveScenarios(target);
        prepare?.Invoke(target);
        if (!Directory.Exists(Path.Combine(target, "migrations"))) GenerateMigrations(target);
        return target;
    }

    /// <summary>Declares data source <c>postgres</c> reading its connection string from <paramref name="variable"/>.</summary>
    public static void AddPostgresDataSource(string modelFolder, string variable) =>
        File.AppendAllText(Path.Combine(modelFolder, "infra", "datasources.yaml"),
            $"postgres: {{ dialect: postgresql, connectionEnv: {variable} }}\n");

    /// <summary>A connection variable name no other test uses (KARU_TEST_RT_&lt;guid&gt;).</summary>
    public static string NewConnectionVariable() => "KARU_TEST_RT_" + Guid.NewGuid().ToString("N").ToUpperInvariant();

    private static void GenerateMigrations(string modelFolder)
    {
        var build = MetamodelBuilder.Build(modelFolder, DataSources.Known);
        Assert.False(build.HasErrors, string.Join(Environment.NewLine, build.Diagnostics));
        var snapshot = ModelSnapshot.From(build.Model!.Entities);
        var migrations = Path.Combine(modelFolder, "migrations");
        var probes = build.Model.DataSources.Select(d => d.Dialect).Distinct(StringComparer.Ordinal).Select(DataSources.Probe).ToList();
        try
        {
            var plan = ScriptWriter.PlanAll(probes, migrations, ModelSnapshot.Empty, snapshot);
            Assert.Empty(plan.Unsupported);
            Assert.Empty(plan.Misaligned);
            foreach (var s in plan.Scripts) ScriptWriter.Write(s.DialectDir, s.Script);
            ScriptWriter.WriteSnapshot(Path.Combine(migrations, ModelSnapshot.FileName), snapshot);
        }
        finally
        {
            foreach (var p in probes) (p as IDisposable)?.Dispose();
        }
    }

    /// <summary>Applies the model's PostgreSQL scripts to the schema of <paramref name="connectionString"/>, like
    /// `karu migrate --datasource postgres`.</summary>
    public static void MigratePostgres(string modelFolder, string connectionString)
    {
        using var provider = new PostgreSqlProvider(connectionString);
        var result = new MigrationRunner(provider).Migrate(Path.Combine(modelFolder, "migrations", PostgreSqlProvider.DialectName));
        Assert.True(result.Succeeded, result.Failure?.Message);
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
    /// <param name="prepare">Edits the fixture copy before its migrations are generated (fixtures only).</param>
    protected RuntimeFactory(string? webRoot, string? fixture = null, Action<string>? prepare = null)
    {
        _sample = fixture is null;
        ModelFolder = fixture is null ? TestSupport.CopyBackoffice() : TestSupport.CopyFixture(fixture, prepare);
        TestSupport.Migrate(ModelFolder);
        WebRoot = webRoot;
        using (TestSupport.SetEnv(
            ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", webRoot), ("KARU_DATASOURCE", null), ("KARU_MODEL_COMMIT", Commit)))
        {
            _ = Server; // build now, while the environment is set
        }
    }

    /// <summary>A sample copy runs in Development, as `serve.sh` starts it (its dev identity is refused elsewhere).
    /// Fixture runtimes keep the default environment unless a subclass says otherwise.</summary>
    private readonly bool _sample;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (_sample) builder.UseEnvironment("Development");
    }

    /// <summary>A client (with cookies) signed in as <paramref name="user"/>.</summary>
    public HttpClient SignedInClient(string user = TestSupport.Manager) =>
        TestSupport.SignIn(CreateClient(), user).GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>Runtime over a temp copy of fixtures/catalogue-refs (Product, Brand, Category with references, and queries).</summary>
public sealed class RefsRuntimeFactory() : RuntimeFactory(null, "catalogue-refs");

/// <summary>Runtime over a temp copy of fixtures/catalogue-ui (the sample plus the catalogue UI file of design D11).</summary>
public sealed class UiRuntimeFactory() : RuntimeFactory(null, "catalogue-ui");

/// <summary>Runtime that also serves a static web root.</summary>
public sealed class WebRootRuntimeFactory(string webRoot) : RuntimeFactory(webRoot);

/// <summary>Collects every formatted log message (thread-safe).</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _messages = [];

    public IReadOnlyList<string> Messages { get { lock (_messages) return [.. _messages]; } }

    public ILogger CreateLogger(string categoryName) => new Capture(this);

    public void Dispose() { }

    private sealed class Capture(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = formatter(state, exception) + (exception is null ? "" : Environment.NewLine + exception);
            lock (owner._messages) owner._messages.Add(text);
        }
    }
}
