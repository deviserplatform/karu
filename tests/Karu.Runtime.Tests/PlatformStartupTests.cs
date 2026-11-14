using Dapper;
using Karu.Data.Sqlite;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

public sealed class PlatformStartupTests
{
    [Fact] public void Sqlite_registry_conflict_is_exit_3_with_rollback() => Conflict(false);
    [PostgresFact] public void Postgres_registry_conflict_is_exit_3_with_rollback() => Conflict(true);

    private static void Conflict(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres, renamedEntity: true);
        new PlatformMigrationRunner(fixture.Provider.PlatformMigrations).Initialize();
        using var db = fixture.Provider.Connections.Open();
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Catalogue.Item'), ('Catalogue.Product')");
        var error = Assert.Throws<RuntimeStartupException>(() => fixture.Build());
        Assert.Equal(3, error.ExitCode);
        Assert.Equal("registryConflict: Registry 'Catalogue.Product' conflicts with its previous identity.", Assert.Single(error.Messages));
        Assert.Equal(new[] { "Catalogue.Item", "Catalogue.Product" }, db.Query<string>("SELECT qualified_name FROM karu_entity_type ORDER BY qualified_name").ToArray());
        Assert.Equal(4, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
    }

    [Fact] public void Sqlite_failed_platform_script_is_exit_3_and_rolls_back_journal() => FailedScript(false);
    [PostgresFact] public void Postgres_failed_platform_script_is_exit_3_and_rolls_back_journal() => FailedScript(true);

    private static void FailedScript(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres);
        using var db = fixture.Provider.Connections.Open();
        // An incompatible pre-existing table fails after the script has created karu_user.
        db.Execute("CREATE TABLE karu_entity_type (id INTEGER PRIMARY KEY)");
        var error = Assert.Throws<RuntimeStartupException>(() => fixture.Build());
        Assert.Equal(3, error.ExitCode);
        Assert.Equal("Platform migration '0001_approvals.sql' failed.", Assert.Single(error.Messages));
        Assert.Equal(0, fixture.PlatformJournalCount());
        Assert.Equal(0, fixture.TableCount("karu_user"));
    }

    [Fact] public void Sqlite_application_gate_never_applies_platform_or_application_scripts() => ApplicationGate(false);
    [PostgresFact] public void Postgres_application_gate_never_applies_platform_or_application_scripts() => ApplicationGate(true);

    private static void ApplicationGate(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres, migrate: false);
        Assert.Equal(3, Assert.Throws<RuntimeStartupException>(() => fixture.Build()).ExitCode);
        Assert.Equal(0, fixture.PlatformJournalCount());
        Assert.Equal(0, fixture.TableCount("catalogue_product"));
    }

    [Fact] public Task Sqlite_concurrent_and_repeated_runtime_startup_preserves_registry_ids() => ConcurrentStartup(false);
    [PostgresFact] public Task Postgres_concurrent_and_repeated_runtime_startup_preserves_registry_ids() => ConcurrentStartup(true);

    private static async Task ConcurrentStartup(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres);
        using var start = new Barrier(2);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(30)));
            using var app = fixture.Build();
        })));
        using var db = fixture.Provider.Connections.Open();
        var before = db.Query("SELECT id, qualified_name FROM karu_entity_type ORDER BY qualified_name")
            .Select(row => $"{row.id}:{row.qualified_name}").ToArray();
        Assert.Equal(3, before.Length);
        Assert.Equal(3, before.Distinct(StringComparer.Ordinal).Count());
        using (var app = fixture.Build()) { }
        Assert.Equal(before, db.Query("SELECT id, qualified_name FROM karu_entity_type ORDER BY qualified_name")
            .Select(row => $"{row.id}:{row.qualified_name}").ToArray());
        Assert.Equal(4, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
    }

    [Fact]
    public async Task Startup_initializes_platform_and_entity_registry_only_after_application_migrations()
    {
        var root = TestSupport.CopyFixture("catalogue-refs");
        try
        {
            TestSupport.Migrate(root);
            await using (var app = RuntimeHost.Build(new(root), env: _ => null)) { }
            await using (var app = RuntimeHost.Build(new(root), env: _ => null)) { }
            using var db = new SqliteProvider(TestSupport.DatabaseOf(root)).Connections.Open();
            Assert.Equal(4, db.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
            Assert.Equal(new[] { "Catalogue.Brand", "Catalogue.Category", "Catalogue.Product" },
                db.Query<string>("SELECT qualified_name FROM karu_entity_type ORDER BY qualified_name").ToArray());
            Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
        }
        finally { Directory.Delete(Path.GetDirectoryName(root)!, true); }
    }
}

internal sealed class PlatformRuntimeFixture : IDisposable
{
    private readonly PgSchema? _schema;
    public string Root { get; }
    public IDialectProvider Provider { get; }
    public bool Postgres => _schema is not null;

    public PlatformRuntimeFixture(bool postgres, bool migrate = true, bool renamedEntity = false, bool identity = false)
    {
        if (postgres) _schema = new PgSchema();
        Root = TestSupport.CopyFixture(identity ? "catalogue-access" : "catalogue-refs", root =>
        {
            if (postgres)
            {
                var sources = Path.Combine(root, "infra/datasources.yaml");
                if (File.ReadAllText(sources).Contains("postgres:"))
                    File.WriteAllText(sources, File.ReadAllText(sources).Replace("KARU_POSTGRES_CONNECTION", "KARU_G4_DATABASE"));
                else TestSupport.AddPostgresDataSource(root, "KARU_G4_DATABASE");
            }
            if (renamedEntity)
            {
                var file = Path.Combine(root, "features/catalogue/catalogue.app.yaml");
                File.WriteAllText(file, File.ReadAllText(file).Replace("  Product:\n", "  Product:\n    renamedFrom: Item\n"));
            }
        });
        Provider = postgres ? new PostgreSqlProvider(_schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Root));
        Provider.RegisterTypeHandlers();
        if (migrate)
        {
            if (postgres) TestSupport.MigratePostgres(Root, _schema!.ConnectionString);
            else TestSupport.Migrate(Root);
        }
        else if (!postgres) Directory.CreateDirectory(Path.GetDirectoryName(TestSupport.DatabaseOf(Root))!);
    }

    public WebApplication Build() => RuntimeHost.Build(new(Root, DataSource: Postgres ? "postgres" : null),
        TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
        name => name == "KARU_G4_DATABASE" ? _schema?.ConnectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);

    public int PlatformJournalCount() => TableCount("karu_platform_migrations");
    public int TableCount(string name)
    {
        using var db = Provider.Connections.Open();
        return db.QuerySingle<int>(Postgres
            ? "SELECT count(*) FROM information_schema.tables WHERE table_schema=current_schema() AND table_name=@name"
            : "SELECT count(*) FROM sqlite_master WHERE type='table' AND name=@name", new { name });
    }

    public void Dispose()
    {
        (Provider as IDisposable)?.Dispose();
        _schema?.Dispose();
        Directory.Delete(Path.GetDirectoryName(Root)!, true);
    }
}
