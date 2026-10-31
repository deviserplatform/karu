using Dapper;
using Karu.DataAccess;
using Xunit.Abstractions;

namespace Karu.DataAccess.Tests;

/// <summary>Q6: Dapper maps a typed platform model (audit entry) on SQLite.</summary>
public class AuditTests(ITestOutputHelper output)
{
    [Fact]
    public void Audit_entry_round_trips_through_dapper()
    {
        DapperSqliteSetup.Register();
        using var conn = Db.Open();
        conn.Execute(AuditStore.CreateTableSql);
        var correlation = Guid.NewGuid();
        var at = new DateTime(2026, 10, 27, 22, 15, 30, 123, DateTimeKind.Utc);
        var id = AuditStore.Insert(conn, new AuditEntry
        {
            At = at, UserName = "alice", Entity = "Order", EntityId = 5, Action = AuditAction.Transition,
            Changes = """{"status":["Draft","Submitted"]}""", CorrelationId = correlation, Success = true,
        });
        AuditStore.Insert(conn, new AuditEntry
        {
            At = at.AddSeconds(1), UserName = "bob", Entity = "Order", EntityId = 5, Action = AuditAction.Update,
            Changes = null, CorrelationId = correlation, Success = false,
        });

        output.WriteLine(string.Join(" | ", conn.Query<string>("SELECT at || ' / ' || action || ' / ' || correlation_id || ' / ' || success FROM audit_entries")));
        var entries = AuditStore.ForEntity(conn, "Order", 5);
        Assert.Equal(2, entries.Count);
        var e = entries[0];
        Assert.Equal(id, e.Id);
        Assert.Equal(at, e.At);
        Assert.Equal(DateTimeKind.Utc, e.At.Kind);
        Assert.Equal(AuditAction.Transition, e.Action);
        Assert.Equal(correlation, e.CorrelationId);
        Assert.True(e.Success);
        Assert.Equal("""{"status":["Draft","Submitted"]}""", e.Changes);
        Assert.Null(entries[1].Changes);
        Assert.False(entries[1].Success);
    }
}
