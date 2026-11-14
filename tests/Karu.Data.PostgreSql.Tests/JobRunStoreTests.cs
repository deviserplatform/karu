using Karu.Data.Jobs;
using Karu.Data.Platform;
using Karu.Tests;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class JobRunStoreTests
{
    static readonly DateTime T0 = new(2026, 11, 13, 9, 0, 0, 123, DateTimeKind.Utc);

    static JobRunStore Store(PgSchema db)
    {
        db.Provider.RegisterTypeHandlers();
        new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize();
        return new JobRunStore(db.Provider);
    }

    [PostgresFact]
    public void Start_then_finish_succeeded_and_failed_round_trip_in_UTC()
    {
        using var db = new PgSchema();
        var store = Store(db);
        var ok = store.Start("Catalogue.Nightly", T0, "commit-A");
        var running = store.Runs("Catalogue.Nightly").Single();
        Assert.Equal(new JobRun(ok, "Catalogue.Nightly", T0, null, "Running", null, "commit-A"), running);
        Assert.Equal(DateTimeKind.Utc, running.StartedAt.Kind);
        store.Finish(ok, "Succeeded", T0.AddSeconds(2), null);
        var bad = store.Start("Catalogue.Nightly", T0.AddHours(1), "commit-A");
        store.Finish(bad, "Failed", T0.AddHours(1).AddSeconds(1), "InvalidOperationException: stock feed missing");
        var runs = store.Runs("Catalogue.Nightly");
        Assert.Equal([bad, ok], runs.Select(r => r.Id)); // newest first
        Assert.Equal(new JobRun(ok, "Catalogue.Nightly", T0, T0.AddSeconds(2), "Succeeded", null, "commit-A"), runs[1]);
        Assert.Equal(new JobRun(bad, "Catalogue.Nightly", T0.AddHours(1), T0.AddHours(1).AddSeconds(1), "Failed", "InvalidOperationException: stock feed missing", "commit-A"), runs[0]);
        Assert.Empty(store.Runs("Catalogue.Other"));
    }

    [PostgresFact]
    public void A_summary_over_1000_characters_is_refused_and_exactly_1000_is_kept()
    {
        using var db = new PgSchema();
        var store = Store(db);
        var id = store.Start("J", T0, "c");
        Assert.Throws<ArgumentException>(() => store.Finish(id, "Failed", T0, new string('x', 1001)));
        Assert.Equal("Running", store.Runs("J").Single().Status); // nothing changed
        store.Finish(id, "Failed", T0, new string('x', 1000));
        Assert.Equal(1000, store.Runs("J").Single().ErrorSummary!.Length);
    }

    [PostgresFact]
    public void Finish_refuses_wrong_status_a_summary_on_success_and_a_row_that_is_not_running()
    {
        using var db = new PgSchema();
        var store = Store(db);
        var id = store.Start("J", T0, "c");
        Assert.Throws<ArgumentException>(() => store.Finish(id, "Running", T0, null));
        Assert.Throws<ArgumentException>(() => store.Finish(id, "Succeeded", T0, "boom"));
        Assert.Throws<InvalidOperationException>(() => store.Finish(id + 100, "Succeeded", T0, null));
        store.Finish(id, "Succeeded", T0, null);
        Assert.Throws<InvalidOperationException>(() => store.Finish(id, "Failed", T0, "late"));
        Assert.Equal("Succeeded", store.Runs("J").Single().Status);
    }

    [PostgresFact]
    public void FailStale_fails_only_running_rows_with_the_host_stopped_text()
    {
        using var db = new PgSchema();
        var store = Store(db);
        var stale1 = store.Start("A", T0, "c1");
        var stale2 = store.Start("B", T0.AddMinutes(1), "c1");
        var done = store.Start("A", T0.AddMinutes(2), "c1");
        store.Finish(done, "Succeeded", T0.AddMinutes(3), null);
        var at = T0.AddHours(5);
        Assert.Equal(2, store.FailStale(at));
        Assert.Equal(0, store.FailStale(at));
        Assert.Equal("The host stopped during the run.", JobRunStore.StaleSummary);
        var a = store.Runs("A");
        Assert.Equal(new JobRun(stale1, "A", T0, at, "Failed", "The host stopped during the run.", "c1"), a.Single(r => r.Id == stale1));
        Assert.Equal("Succeeded", a.Single(r => r.Id == done).Status);
        Assert.Equal(new JobRun(stale2, "B", T0.AddMinutes(1), at, "Failed", "The host stopped during the run.", "c1"), store.Runs("B").Single());
    }

    [PostgresFact]
    public void Job_names_compare_byte_for_byte()
    {
        using var db = new PgSchema();
        var store = Store(db);
        store.Start("Catalogue.Nightly", T0, "c");
        store.Start("catalogue.nightly", T0, "c");
        Assert.Single(store.Runs("Catalogue.Nightly"));
        Assert.Single(store.Runs("catalogue.nightly"));
    }

    [PostgresFact]
    public void Same_history_on_every_provider()
    {
        var clock = new TestClock(T0);
        var path = Path.Combine(Path.GetTempPath(), "karu-jobrun-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using var pg = new PgSchema();
            var sqlite = new Karu.Data.Sqlite.SqliteProvider(path);
            sqlite.RegisterTypeHandlers();
            pg.Provider.RegisterTypeHandlers();
            var histories = new List<IReadOnlyList<(string, DateTime, DateTime?, string, string?, string)>>();
            foreach (var provider in new Karu.Data.Dialect.IDialectProvider[] { sqlite, pg.Provider })
            {
                new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
                var store = new JobRunStore(provider);
                clock.Set(T0);
                var first = store.Start("Catalogue.Nightly", clock.UtcNow, "commit-A");
                clock.Advance(TimeSpan.FromSeconds(3));
                store.Finish(first, "Succeeded", clock.UtcNow, null);
                clock.Advance(TimeSpan.FromHours(1));
                var second = store.Start("Catalogue.Nightly", clock.UtcNow, "commit-A");
                clock.Advance(TimeSpan.FromMilliseconds(250));
                store.Finish(second, "Failed", clock.UtcNow, "InvalidOperationException: stock feed missing");
                histories.Add(store.Runs("Catalogue.Nightly").Select(r => (r.JobName, r.StartedAt, r.FinishedAt, r.Status, r.ErrorSummary, r.ModelCommit)).ToArray());
            }
            Assert.Equal(2, histories[0].Count);
            Assert.Equal(histories[0], histories[1]);
        }
        finally
        {
            foreach (var f in new[] { path, path + "-wal", path + "-shm", path + "-journal" }) if (File.Exists(f)) File.Delete(f);
        }
    }
}
