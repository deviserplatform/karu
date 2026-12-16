using Karu.Data.Jobs;
using Karu.Data.Platform;
using Karu.Tests;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class JobRunStoreTestsSpecific
{
    static readonly DateTime T0 = new(2026, 11, 13, 9, 0, 0, 123, DateTimeKind.Utc);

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
