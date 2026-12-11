using Dapper;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.Sqlite.Tests;

public sealed class NotificationDocsTests
{
    [Fact]
    public void Platform_tables_doc_names_every_notification_table_column_check_and_index()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "design", "platform-tables.md"))) dir = dir.Parent;
        var doc = File.ReadAllText(Path.Combine(dir!.FullName, "docs", "design", "platform-tables.md"));
        var section = doc[doc.IndexOf("## Notifications (change: add-notifications)", StringComparison.Ordinal)..doc.IndexOf("## Transaction rule", StringComparison.Ordinal)];

        using var fixture = new TestSupport.TempDb();
        new PlatformMigrationRunner(fixture.Provider.PlatformMigrations).Initialize();
        using var db = fixture.Open();
        foreach (var table in new[] { "karu_notification_channel", "karu_notification_definition", "karu_notification", "karu_notification_delivery" })
        {
            Assert.Contains($"`{table}`", section);
            foreach (var column in db.Query($"PRAGMA table_info('{table}')").Select(row => (string)row.name))
                Assert.Contains(column == "id" ? "`id` PK" : $"`{column}`", section);
        }
        foreach (var index in db.Query<string>("SELECT name FROM sqlite_master WHERE type='index' AND name LIKE 'ix_karu_notification%'"))
            Assert.Contains($"`{index} ", section);
        foreach (var check in new[] { "(entity_type_id IS NULL) = (record_key IS NULL)", "status IN ('Pending','Sent','Failed')", "attempts >= 0",
                     "(status = 'Sent') = (sent_at IS NOT NULL)", "status <> 'Pending' OR next_attempt_at IS NOT NULL", "UNIQUE `(notification_id, channel_id)`" })
            Assert.Contains(check, section);
        Assert.Contains("next_attempt_at", section);
        Assert.Contains("In-app rule", section);
        Assert.Contains("After-commit rule", section);
    }
}
