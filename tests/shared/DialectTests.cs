using System.Data.Common;
using Karu.Data.Platform;
using Karu.Data.Query;
using Karu.Data.Schema;

namespace Karu.Tests;

/// <summary>Smoke tests of the core <c>Dialect</c> members and of <c>TestDb</c> (design D2, D4), run for each provider.</summary>
public sealed class DialectTests
{
    private static void Run(DbConnection c, string sql)
    {
        if (!string.IsNullOrEmpty(sql)) TestSupport.Exec(c, sql);
    }

    private static long Count(DbConnection c, string sql) => Convert.ToInt64(TestSupport.Scalar(c, sql));

    [Fact]
    public void Name_is_the_name_of_the_offline_provider_and_the_catalogue_data_source()
    {
        Assert.Equal(Dialect.Name, Dialect.OfflineProvider().Name);
        Assert.Equal(Dialect.Name, TestSupport.Catalogue().DataSource.Dialect);
    }

    [Fact]
    public void GoldenFile_names_the_file_of_the_provider_in_its_golden_folder()
    {
        Assert.EndsWith($"{Path.DirectorySeparatorChar}golden", Dialect.GoldenDir);
        Assert.True(Directory.Exists(Dialect.GoldenDir), Dialect.GoldenDir);
        Assert.Equal($"product_list_default.{Dialect.Name}.sql", Dialect.GoldenFile("product_list_default"));
        Assert.True(File.Exists(Path.Combine(Dialect.GoldenDir, Dialect.GoldenFile("product_list_default"))));
    }

    [Fact]
    public void OfflineProvider_compiles_a_golden_without_a_server()
    {
        var provider = Dialect.OfflineProvider();
        var compiled = provider.QueryCompiler.Compile(QueryResolver.ListQuery(TestSupport.Product(), new ListRequest()).Query!);
        TestSupport.AssertGolden(Dialect.GoldenFile("product_list_default"), $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    [DbFact]
    public void Two_TestDbs_are_separate_databases()
    {
        using var first = new TestDb();
        using var second = new TestDb();
        using (var c = first.Open()) TestSupport.Exec(c, "CREATE TABLE only_in_first (id INTEGER)");

        using (var c = first.Open()) Assert.Equal(0L, Count(c, "SELECT COUNT(*) FROM only_in_first"));
        using (var c = second.Open())
            Assert.ThrowsAny<DbException>(() => TestSupport.Scalar(c, "SELECT COUNT(*) FROM only_in_first"));
    }

    [DbFact]
    public void NewProvider_sees_the_same_database_as_the_first_provider()
    {
        using var db = new TestDb();
        using (var c = db.Open()) TestSupport.Exec(c, "CREATE TABLE shared_table (id INTEGER)");

        var other = db.NewProvider();
        Assert.NotSame(db.Provider, other);
        try
        {
            using var c = other.Connections.Open();
            Assert.Equal(0L, Count(c, "SELECT COUNT(*) FROM shared_table"));
        }
        finally { (other as IDisposable)?.Dispose(); }
    }

    [DbFact]
    public void The_database_is_gone_after_Dispose()
    {
        var db = new TestDb();
        using (var c = db.Open()) TestSupport.Exec(c, "CREATE TABLE t (id INTEGER)");
        Assert.True(db.Exists());

        db.Dispose();

        Assert.False(db.Exists());
    }

    [DbFact]
    public void IdColumn_and_TimestampColumn_make_a_table_with_generated_ids()
    {
        using var db = new TestDb();
        using var c = db.Open();
        TestSupport.Exec(c, $"CREATE TABLE ts_rows (id {Dialect.IdColumn}, at {Dialect.TimestampColumn} NOT NULL, label TEXT)");
        TestSupport.Exec(c, "INSERT INTO ts_rows (at, label) VALUES ('2026-11-13T09:00:00Z', 'a')");
        TestSupport.Exec(c, "INSERT INTO ts_rows (at, label) VALUES ('2026-11-13T10:00:00Z', 'b')");

        Assert.Equal(2L, Count(c, "SELECT COUNT(*) FROM ts_rows WHERE id IS NOT NULL AND at IS NOT NULL"));
        Assert.Equal(1L, Count(c, "SELECT MIN(id) FROM ts_rows"));
    }

    [DbFact]
    public void ResetIdentity_makes_the_next_generated_id_follow_the_explicit_ones()
    {
        using var db = new TestDb();
        using var c = db.Open();
        TestSupport.Exec(c, $"CREATE TABLE explicit_ids (id {Dialect.IdColumn}, label TEXT)");
        TestSupport.Exec(c, "INSERT INTO explicit_ids (id, label) VALUES (10, 'a')");
        TestSupport.Exec(c, "INSERT INTO explicit_ids (id, label) VALUES (20, 'b')");

        Run(c, Dialect.ResetIdentity("explicit_ids", 20));
        TestSupport.Exec(c, "INSERT INTO explicit_ids (label) VALUES ('next')");

        Assert.Equal(21L, Count(c, "SELECT id FROM explicit_ids WHERE label = 'next'"));
    }

    [DbFact]
    public void SetNextId_sets_the_next_id_of_a_platform_table()
    {
        using var db = new TestDb();
        new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize();
        using var c = db.Open();

        Run(c, Dialect.SetNextId("karu_entity_type", 4_294_967_296));
        TestSupport.Exec(c, "INSERT INTO karu_entity_type (qualified_name) VALUES ('Catalogue.Product')");

        Assert.Equal(4_294_967_297L, Count(c, "SELECT id FROM karu_entity_type WHERE qualified_name = 'Catalogue.Product'"));
    }

    [DbFact]
    public void FailingTrigger_fails_matching_rows_with_its_message_and_passes_the_rest_until_dropped()
    {
        using var db = new TestDb();
        using var c = db.Open();
        TestSupport.Exec(c, $"CREATE TABLE items (id {Dialect.IdColumn}, action TEXT NOT NULL)");
        Run(c, Dialect.FailingTrigger("fail_completed", "items", "completed is refused", "NEW.action='Completed'"));

        TestSupport.Exec(c, "INSERT INTO items (action) VALUES ('Open')");
        var failure = Assert.ThrowsAny<DbException>(() => TestSupport.Exec(c, "INSERT INTO items (action) VALUES ('Completed')"));
        Assert.Contains("completed is refused", failure.Message);
        Assert.Equal(1L, Count(c, "SELECT COUNT(*) FROM items"));

        Run(c, Dialect.DropTrigger("fail_completed", "items"));
        TestSupport.Exec(c, "INSERT INTO items (action) VALUES ('Completed')");
        Assert.Equal(2L, Count(c, "SELECT COUNT(*) FROM items"));
    }

    [DbFact]
    public void FailingTrigger_without_a_condition_fails_every_row_of_the_given_event()
    {
        using var db = new TestDb();
        using var c = db.Open();
        TestSupport.Exec(c, $"CREATE TABLE entries (id {Dialect.IdColumn}, label TEXT NOT NULL)");
        TestSupport.Exec(c, "INSERT INTO entries (label) VALUES ('a')");
        Run(c, Dialect.FailingTrigger("fail_update", "entries", "it's frozen", events: "UPDATE"));

        TestSupport.Exec(c, "INSERT INTO entries (label) VALUES ('b')");
        var failure = Assert.ThrowsAny<DbException>(() => TestSupport.Exec(c, "UPDATE entries SET label = 'c' WHERE label = 'a'"));
        Assert.Contains("it's frozen", failure.Message);
        Assert.Equal(2L, Count(c, "SELECT COUNT(*) FROM entries WHERE label IN ('a','b')"));
    }
}
