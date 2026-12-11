using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.Sqlite.Tests;

/// <summary>Design D12: the runner's session hook (foreign keys off for the script, checked before commit, on after).</summary>
public sealed class PlatformMigrationSessionTests
{
    private const string Create =
        "CREATE TABLE rk_parent (id INTEGER PRIMARY KEY, name TEXT NOT NULL);" +
        "CREATE TABLE rk_child (id INTEGER PRIMARY KEY, parent_id INTEGER NOT NULL REFERENCES rk_parent(id));" +
        "INSERT INTO rk_parent VALUES (1,'a'),(2,'b'); INSERT INTO rk_child VALUES (10,1),(11,2);";

    private const string Rebuild =
        "CREATE TABLE rk_parent_new (id INTEGER PRIMARY KEY, name TEXT NOT NULL, extra TEXT);" +
        "INSERT INTO rk_parent_new (id, name) SELECT id, name FROM rk_parent;" +
        "DROP TABLE rk_parent; ALTER TABLE rk_parent_new RENAME TO rk_parent;";

    [Fact]
    public void Rebuilding_a_referenced_table_succeeds_and_keeps_foreign_keys_on()
    {
        using var db = new TempDb();
        db.Run(Create);
        db.Run(Rebuild);
        using var c = db.Provider.Connections.Open();
        Assert.Equal(2, c.QuerySingle<int>("SELECT count(*) FROM rk_parent"));
        Assert.Contains(c.Query("PRAGMA table_info('rk_parent')"), row => (string)row.name == "extra");
        Assert.Equal(2, c.QuerySingle<int>("SELECT count(*) FROM rk_child"));
        Assert.Equal(9, c.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.All(db.ProbedAfterScript, value => Assert.Equal(1L, value));
        Assert.Equal(2, db.ProbedAfterScript.Count);
        Assert.Equal(1L, c.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void Dangling_reference_fails_naming_the_script_and_table_and_commits_nothing()
    {
        using var db = new TempDb();
        db.Run(Create);
        var error = Assert.Throws<PlatformMigrationException>(() =>
            db.Run("INSERT INTO karu_user_role (user_id, role) VALUES (999, 'Sales'); CREATE TABLE rk_leftover (id INTEGER);"));
        Assert.Equal("Platform migration rk_test_2.sql left broken references in karu_user_role", error.Message);
        using var c = db.Provider.Connections.Open();
        Assert.Equal(8, c.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.Equal(0, c.QuerySingle<int>("SELECT count(*) FROM karu_user_role"));
        Assert.Equal(0, c.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE name = 'rk_leftover'"));
        Assert.Equal(1L, db.ProbedAfterScript[^1]);
        Assert.Equal(1L, c.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void Dangling_reference_in_a_business_table_does_not_stop_startup()
    {
        using var db = new TempDb();
        db.Run(Create);
        db.Run("DELETE FROM rk_parent WHERE id = 2;");
        db.Initialize(db.Scripts);
        using var c = db.Provider.Connections.Open();
        Assert.Equal(9, c.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.Single(c.Query("PRAGMA foreign_key_check"));
        Assert.Equal(1L, c.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void Script_that_throws_after_a_rebuild_leaves_the_journal_and_table_unchanged()
    {
        using var db = new TempDb();
        db.Run(Create);
        Assert.ThrowsAny<DbException>(() => db.Run(Rebuild + " THIS IS NOT SQL;"));
        using var c = db.Provider.Connections.Open();
        Assert.Equal(8, c.QuerySingle<int>("SELECT count(*) FROM karu_platform_migrations"));
        Assert.DoesNotContain(c.Query("PRAGMA table_info('rk_parent')"), row => (string)row.name == "extra");
        Assert.Equal(0, c.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE name = 'rk_parent_new'"));
        Assert.Equal(1L, db.ProbedAfterScript[^1]);
        Assert.Equal(1L, c.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void Existing_dangling_reference_is_found_on_a_start_that_runs_no_script()
    {
        using var db = new TempDb();
        db.Run(Create);
        using (var c = db.Provider.Connections.Open())
        {
            c.Execute("PRAGMA foreign_keys = OFF; INSERT INTO karu_user_role (user_id, role) VALUES (999, 'Sales');");
        }
        var error = Assert.Throws<PlatformMigrationException>(() => db.Initialize(db.Scripts));
        Assert.Equal("Platform migration rk_test_1.sql left broken references in karu_user_role", error.Message);
    }

    private sealed class TempDb : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"karu-platform-session-{Guid.NewGuid():N}.db");
        private readonly List<PlatformScript> _extra = [];

        public TempDb()
        {
            Provider = new SqliteProvider(_path);
            new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize();
            using var c = Provider.Connections.Open();
            c.Execute("CREATE TABLE rk_probe (v INTEGER NOT NULL)");
        }

        public SqliteProvider Provider { get; }
        public IReadOnlyList<PlatformScript> Scripts => _extra;

        public List<long> ProbedAfterScript
        {
            get
            {
                using var c = Provider.Connections.Open();
                return c.Query<long>("SELECT v FROM rk_probe ORDER BY rowid").ToList();
            }
        }

        /// <summary>Appends a platform script after the shipped ones and starts the runner.</summary>
        public void Run(string sql)
        {
            var next = new PlatformScript(100 + _extra.Count, $"rk_test_{_extra.Count + 1}.sql", sql);
            Initialize([.. _extra, next]);
            _extra.Add(next);
        }

        public void Initialize(IReadOnlyList<PlatformScript> extra) =>
            new PlatformMigrationRunner(new Appending(Provider.PlatformMigrations, extra)).Initialize();

        public void Dispose() { if (File.Exists(_path)) File.Delete(_path); }
    }

    /// <summary>The ScriptOverride pattern: the real provider plus extra scripts; the session also records PRAGMA foreign_keys after the script.</summary>
    private sealed class Appending(IPlatformMigrationProvider inner, IReadOnlyList<PlatformScript> extra) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts { get; } = [.. inner.Scripts, .. extra];
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
        public IMigrationSessionSql? Session { get; } = new Probing(inner.Session!);
    }

    private sealed class Probing(IMigrationSessionSql real) : IMigrationSessionSql
    {
        public string? BeforeScript => real.BeforeScript;
        public string? ForeignKeyCheck => real.ForeignKeyCheck;
        public string? AfterScript => real.AfterScript +
            " INSERT INTO rk_probe(v) SELECT foreign_keys FROM pragma_foreign_keys;";
    }
}
