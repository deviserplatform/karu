using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Data.Query;
using Karu.Data.Sqlite;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioContextTests
{
    [Fact]
    public void Context_applies_committed_migrations_to_a_private_multiconnection_database_and_cleans_it()
    {
        using var fixture = new ScenarioFixture();
        var sentinel = File.ReadAllBytes(fixture.DeploymentFile);
        var snapshot = File.ReadAllBytes(Path.Combine(fixture.Root, "migrations", "model-snapshot.json"));
        var migrations = Fingerprints(Path.Combine(fixture.Root, "migrations"));
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics.Select(d => d.ToString())));
        using var suite = result.Suite!;
        string temporary;
        using (var context = suite.OpenCase(suite.Cases[0]))
        {
            temporary = context.Directory;
            Assert.IsType<SqliteProvider>(context.Provider);
            Assert.True(File.Exists(context.DatabaseFile));
            Assert.NotEqual(fixture.DeploymentFile, context.DatabaseFile);
            using var first = context.Provider.Connections.Open();
            using var second = context.Provider.Connections.Open();
            Assert.NotSame(first, second);
            Assert.Equal(first.DataSource, second.DataSource);
            using (var journal = first.CreateCommand())
            {
                journal.CommandText = "PRAGMA journal_mode=WAL";
                Assert.Equal("wal", journal.ExecuteScalar());
            }
            var entity = context.Model.FindEntity("Catalogue.Brand")!;
            var caller = context.CallerFor(suite.Cases[0].Steps[0].Identity);
            var created = context.Records.Create(entity, JsonSerializer.SerializeToElement(new { name = "Private brand" }), caller);
            Assert.True(created.IsValid);
            var listed = context.Records.List(entity, new ListRequest(), caller);
            Assert.Equal("Private brand", Assert.Single(listed.Items)["name"]);
            // Merely open idle handles do not retain a WAL session after the engine closes its writer.
            using var journalTransaction = first.BeginTransaction();
            using var journalProbe = first.CreateCommand();
            journalProbe.Transaction = journalTransaction;
            journalProbe.CommandText = "PRAGMA journal_mode";
            Assert.True(File.Exists(context.DatabaseFile + "-wal"), "mode=" + journalProbe.ExecuteScalar() + "; files=" + string.Join(',', Directory.GetFiles(temporary).Select(Path.GetFileName)));
            Assert.True(File.Exists(context.DatabaseFile + "-shm"));
            Assert.Equal(FixedScenarioTimeProvider.DefaultNow, context.Clock.GetUtcNow());
        }
        Assert.False(System.IO.Directory.Exists(temporary));
        Assert.Equal(sentinel, File.ReadAllBytes(fixture.DeploymentFile));
        Assert.Equal(snapshot, File.ReadAllBytes(Path.Combine(fixture.Root, "migrations", "model-snapshot.json")));
        Assert.Equal(migrations, Fingerprints(Path.Combine(fixture.Root, "migrations")));
    }

    [Theory]
    [InlineData("missing-scripts")]
    [InlineData("missing-snapshot")]
    [InlineData("unreviewed")]
    [InlineData("broken")]
    [InlineData("snapshot")]
    [InlineData("columns")]
    public void Invalid_committed_schema_fails_setup_without_leaking_a_private_directory(string fault)
    {
        using var fixture = new ScenarioFixture();
        var migrations = Path.Combine(fixture.Root, "migrations");
        if (fault == "missing-scripts") Directory.Delete(Path.Combine(migrations, "sqlite"), true);
        if (fault == "missing-snapshot") File.Delete(Path.Combine(migrations, "model-snapshot.json"));
        if (fault is "unreviewed" or "broken") fixture.Write("migrations/sqlite/9999_probe.sql",
            fault == "unreviewed" ? "SELECT karu_review('fixture review');\n" : "THIS IS NOT SQL;\n");
        if (fault == "snapshot")
        {
            var path = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
            File.WriteAllText(path, File.ReadAllText(path).Replace("precision: 12", "precision: 13", StringComparison.Ordinal));
        }
        if (fault == "columns") fixture.Write("features/catalogue/BrandSummary.sqlite.sql", "SELECT @minPrice AS wrong_column;");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        using var suite = result.Suite!;
        var before = PrivateDirectories();
        var failure = Assert.Throws<ScenarioFailure>(() => suite.OpenCase(suite.Cases[0]));
        Assert.Equal(ScenarioPhase.Setup, failure.Phase);
        Assert.NotEmpty(failure.Problem.Actual);
        Assert.DoesNotContain("THIS IS NOT SQL", failure.Problem.Actual);
        Assert.Equal(before, PrivateDirectories());
        Assert.Equal("DEPLOYMENT SENTINEL, NOT SQLITE", File.ReadAllText(fixture.DeploymentFile));
    }

    [Fact]
    public void Composition_failure_and_throwing_disposal_still_remove_the_database_and_sidecars()
    {
        using var fixture = new ScenarioFixture();
        using var suite = ScenarioPreparation.Prepare(fixture.Root).Suite!;
        var before = PrivateDirectories();
        var failure = Assert.Throws<ScenarioFailure>(() => suite.OpenCase(suite.Cases[0], _ => throw new InvalidOperationException("private failure detail")));
        Assert.DoesNotContain("private failure detail", failure.Message);
        Assert.Equal(before, PrivateDirectories());
        var probe = new DisposalProbe();
        var context = suite.OpenCase(suite.Cases[0], invoker => { probe.Inner = invoker; return probe; });
        var root = context.Directory;
        File.WriteAllText(Path.Combine(root, "owned-sidecar-probe"), "owned");
        Assert.Equal(ScenarioPhase.Cleanup, Assert.Throws<ScenarioFailure>(context.Dispose).Phase);
        Assert.True(probe.Disposed);
        Assert.False(Directory.Exists(root));
        using var later = suite.OpenCase(suite.Cases[0]);
        Assert.True(File.Exists(later.DatabaseFile));
    }

    [Fact]
    public void Suite_disposes_live_contexts_before_disposing_the_preparation()
    {
        using var fixture = new ScenarioFixture();
        var suite = ScenarioPreparation.Prepare(fixture.Root).Suite!;
        var context = suite.OpenCase(suite.Cases[0]);
        var root = context.Directory;
        suite.Dispose();
        Assert.False(Directory.Exists(root));
        Assert.Throws<ObjectDisposedException>(() => suite.OpenCase(suite.Cases[0]));
    }

    [Fact]
    public void Deployment_environment_is_ignored_and_a_postgresql_only_model_is_refused()
    {
        using var fixture = new ScenarioFixture();
        var names = new[] { "KARU_DATASOURCE", "KARU_DATABASE", "KARU_TEST_POSTGRES" };
        var saved = names.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            foreach (var name in names) Environment.SetEnvironmentVariable(name, "UNREACHABLE DEPLOYMENT SENTINEL");
            using (var suite = ScenarioPreparation.Prepare(fixture.Root).Suite!)
            using (var context = suite.OpenCase(suite.Cases[0])) Assert.IsType<SqliteProvider>(context.Provider);
            fixture.Write("infra/datasources.yaml", "default: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }\n");
            var result = ScenarioPreparation.Prepare(fixture.Root);
            Assert.False(result.Succeeded);
            Assert.Contains(result.Problems, p => p.Actual.Contains("SQLite-only", StringComparison.Ordinal));
        }
        finally { for (var i = 0; i < names.Length; i++) Environment.SetEnvironmentVariable(names[i], saved[i]); }
    }

    [Theory]
    [InlineData("missing", "KARU912")]
    [InlineData("unusable", "KARU914")]
    [InlineData("stale", "KARU913")]
    public void Extension_output_is_checked_without_building_or_rewriting_it(string fault, string code)
    {
        using var fixture = new ScenarioFixture();
        var project = Path.Combine(fixture.Root, "extensions/Catalogue.Extensions");
        var output = Path.Combine(project, "bin/Debug/net10.0/Catalogue.Extensions.dll");
        Assert.True(File.Exists(output));
        if (fault == "missing") Directory.Delete(Path.Combine(project, "bin"), true);
        if (fault == "unusable") File.WriteAllText(output, "NOT A MANAGED ASSEMBLY");
        if (fault == "stale")
        {
            var source = Path.Combine(project, "IsPremium.cs");
            File.AppendAllText(source, "\nTHIS IS NOT COMPILABLE C SHARP\n");
            File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(output).AddMinutes(5));
        }
        var before = Directory.GetFiles(project, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))));
        var result = ScenarioPreparation.Prepare(fixture.Root);
        using var suite = result.Suite;
        Assert.Contains(result.Diagnostics, d => d.Code == code);
        Assert.Equal(fault == "stale", result.Succeeded);
        Assert.Equal(before.OrderBy(p => p.Key), Directory.GetFiles(project, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))).OrderBy(p => p.Key));
    }

    // ---- mapped entities (add-storage-mapping 12.1) ----

    static string LegacyOrders()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "legacy-orders");
    }

    static string CopyLegacyOrders()
    {
        var copy = Path.Combine(Path.GetTempPath(), "karu-legacy-" + Guid.NewGuid().ToString("N"));
        foreach (var file in Directory.GetFiles(LegacyOrders(), "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(LegacyOrders(), file);
            if (relative.StartsWith("data" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy, relative))!);
            File.Copy(file, Path.Combine(copy, relative));
        }
        return copy;
    }

    [Fact]
    public void Mapped_tables_are_created_in_reference_order_before_any_migration()
    {
        var model = Karu.Model.MetamodelBuilder.Build(LegacyOrders());
        Assert.Empty(model.Diagnostics);
        var order = Karu.Data.Migrations.MappedFixture.InReferenceOrder(model.Model!).Select(e => e.Table).ToList();
        Assert.Equal(10, order.Count);
        void Before(string first, string second) => Assert.True(order.IndexOf(first) < order.IndexOf(second), $"{first} before {second}: {string.Join(',', order)}");
        Before("categories", "products");
        Before("Customers", "Orders");
        Before("employees", "Orders");
        Before("Orders", "order_items");
        Before("products", "order_items");
        Before("Orders", "order_details");
        Before("products", "order_details");
        Before("shippers", "territories");
        var provider = new SqliteProvider(Path.Combine(Path.GetTempPath(), "karu-fixture-" + Guid.NewGuid().ToString("N") + ".db"));
        var statements = Karu.Data.Migrations.MappedFixture.Statements(model.Model!, provider);
        int At(string fragment) => statements.ToList().FindIndex(x => x.StartsWith("CREATE TABLE", StringComparison.Ordinal) && x.Contains(fragment));
        Assert.True(At("\"Orders\"") >= 0 && At("\"Orders\"") < At("order_items"));
    }

    [Fact]
    public void A_model_with_only_mapped_entities_needs_no_migrations_and_gets_its_tables_checked_and_cleaned_up()
    {
        var root = CopyLegacyOrders();
        try
        {
            Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
            Directory.CreateDirectory(Path.Combine(root, "data"));
            var deployment = Path.Combine(root, "data", "legacy-orders.db");
            File.WriteAllText(deployment, "deployment sentinel");
            var result = ScenarioPreparation.Prepare(root);
            Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics.Select(d => d.ToString())));
            using var suite = result.Suite!;
            string temporary;
            using (var context = suite.OpenCase(suite.Cases[0]))
            {
                temporary = context.Directory;
                using var connection = context.Provider.Connections.Open();
                var tables = context.Provider.Introspector.Read(connection, new Karu.Data.Schema.SchemaFilter()).Tables.Select(t => t.Name).ToList();
                foreach (var table in new[] { "categories", "Customers", "employees", "products", "Orders", "order_items", "product_sales" })
                    Assert.Contains(table, tables);
                Assert.DoesNotContain(Karu.Data.Migrations.MappedSchemaCheck.Check(context.Model, context.Provider, connection, "sqlite"),
                    f => f.Severity == Karu.Data.Migrations.MappedSchemaSeverity.Error);
            }
            Assert.False(Directory.Exists(temporary));
            Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
            Assert.Equal("deployment sentinel", File.ReadAllText(deployment));
        }
        finally { Directory.Delete(root, true); }
    }

    static KeyValuePair<string, string>[] Fingerprints(string directory) => Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
        .Select(path => new KeyValuePair<string, string>(Path.GetRelativePath(directory, path), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))))
        .OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();

    static string[] PrivateDirectories() => Directory.GetDirectories(Path.GetTempPath(), "karu-scenario-case-*").Order(StringComparer.Ordinal).ToArray();

    sealed class DisposalProbe : IExtensionInvoker, IDisposable
    {
        public IExtensionInvoker Inner { get; set; } = null!;
        public bool Disposed { get; private set; }
        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) => Inner.InvokeAsync(contract, input, ct);
        public void Dispose() { Disposed = true; throw new InvalidOperationException("must not suppress directory cleanup"); }
    }
}
