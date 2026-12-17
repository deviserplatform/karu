using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "SQL Server write gate" and "SQL Server read snapshot" (design D11).</summary>
public class TransactionTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(200);

    private static void CreateBrand(TestDb db)
    {
        using var c = db.Open();
        Exec(c, DdlTests.Render(db.Provider, DdlTests.Brand()));
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES (N'Acme')");
    }

    private static int Isolation(DbConnection c) =>
        Convert.ToInt32(Scalar(c, "SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID"));

    private const int ReadCommitted = 2;
    private const int Snapshot = 5;

    [DbFact]
    public void Gate_held_by_another_writer_fails_busy_after_the_timeout_and_rolls_back()
    {
        using var db = new TestDb();
        using var first = db.Open();
        using var holder = db.Provider.BeginWriteTransaction(first, TimeSpan.FromSeconds(5));
        using var second = db.Open();

        var clock = Stopwatch.StartNew();
        var busy = Assert.Throws<ApprovalBusyException>(() => db.Provider.BeginWriteTransaction(second, Short));
        clock.Stop();

        Assert.InRange(clock.ElapsedMilliseconds, 150, 1500);
        Assert.Equal("approvalBusy", busy.Code);
        Assert.Equal("Approval work is busy; try again.", busy.Message);
        var cause = Assert.IsType<TimeoutException>(busy.InnerException);
        Assert.Equal("sp_getapplock returned -1", cause.Message);
        // The second connection's transaction is gone: nothing is open on it, and it is still usable.
        Assert.Equal(0, Scalar(second, "SELECT @@TRANCOUNT"));
        Assert.Equal(1, Scalar(second, "SELECT 1"));
        // The holder still holds the gate.
        Assert.Equal(1, first.ExecuteScalar<int>("SELECT @@TRANCOUNT", transaction: holder));
    }

    [DbFact]
    public void Gate_is_released_on_rollback_commit_and_dispose()
    {
        using var db = new TestDb();
        using var first = db.Open();
        using var second = db.Open();

        var held = db.Provider.BeginWriteTransaction(first, TimeSpan.FromSeconds(5));
        held.Rollback();
        using (var next = db.Provider.BeginWriteTransaction(second, Short)) next.Commit();

        held = db.Provider.BeginWriteTransaction(first, TimeSpan.FromSeconds(5));
        held.Commit();
        using (var next = db.Provider.BeginWriteTransaction(second, Short)) next.Rollback();

        db.Provider.BeginWriteTransaction(first, TimeSpan.FromSeconds(5)).Dispose();
        using (var next = db.Provider.BeginWriteTransaction(second, Short)) next.Rollback();
    }

    [DbFact]
    public void Gate_waits_for_the_holder_and_is_granted_when_it_ends()
    {
        using var db = new TestDb();
        using var first = db.Open();
        using var second = db.Open();
        var held = db.Provider.BeginWriteTransaction(first, TimeSpan.FromSeconds(5));
        var waiter = Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            using var tx = db.Provider.BeginWriteTransaction(second, TimeSpan.FromSeconds(10));
            tx.Commit();
            return clock.ElapsedMilliseconds;
        });
        Thread.Sleep(400);
        Assert.False(waiter.IsCompleted);
        held.Commit();
        Assert.True(waiter.Result >= 300);
    }

    [DbFact]
    public void The_gate_transaction_runs_statements_and_commits()
    {
        using var db = new TestDb();
        CreateBrand(db);
        using var c = db.Open();
        using (var tx = db.Provider.BeginWriteTransaction(c, TimeSpan.FromSeconds(5)))
        {
            c.Execute("INSERT INTO catalogue_brand (name) VALUES (N'Zed')", transaction: tx);
            tx.Commit();
        }
        Assert.Equal(2, Scalar(c, "SELECT COUNT(*) FROM catalogue_brand"));
    }

    [DbFact]
    public void Reader_does_not_block_on_an_uncommitted_writer_and_sees_the_committed_value()
    {
        using var db = new TestDb();
        CreateBrand(db);
        using var writer = db.Open();
        using var write = writer.BeginTransaction();
        writer.Execute("UPDATE catalogue_brand SET name = N'Beta' WHERE name = N'Acme'", transaction: write);

        using var reader = db.Open();
        var clock = Stopwatch.StartNew();
        string? seen;
        using (var read = db.Provider.BeginReadTransaction(reader))
        {
            seen = reader.QuerySingle<string>("SELECT name FROM catalogue_brand", transaction: read);
            read.Commit();
        }
        clock.Stop();

        Assert.Equal("Acme", seen);
        Assert.True(clock.ElapsedMilliseconds < 3000, $"the snapshot read took {clock.ElapsedMilliseconds} ms");
    }

    [DbFact]
    public void A_snapshot_keeps_its_view_while_a_writer_commits()
    {
        using var db = new TestDb();
        CreateBrand(db);
        using var reader = db.Open();
        using var read = db.Provider.BeginReadTransaction(reader);
        Assert.Equal(IsolationLevel.Snapshot, read.IsolationLevel);
        Assert.Same(reader, read.Connection);
        Assert.Equal("Acme", reader.QuerySingle<string>("SELECT name FROM catalogue_brand", transaction: read));
        using (var writer = db.Open()) Exec(writer, "UPDATE catalogue_brand SET name = N'Beta'");
        Assert.Equal("Acme", reader.QuerySingle<string>("SELECT name FROM catalogue_brand", transaction: read));
        read.Commit();
        Assert.Equal("Beta", reader.QuerySingle<string>("SELECT name FROM catalogue_brand"));
    }

    public enum End { Commit, Rollback, Dispose }

    /// <summary>Runs a snapshot read on a pool of one connection, ends it as asked and returns the session's isolation level on the
    /// connection the next unit of work gets back.</summary>
    private static int IsolationAfter(TestDb db, End end)
    {
        using var provider = new SqlServerProvider(db.ConnectionString + ";Max Pool Size=1;Pooling=true");
        int spid;
        using (var c = provider.Connections.Open())
        {
            spid = Convert.ToInt32(Scalar(c, "SELECT @@SPID"));
            var read = provider.BeginReadTransaction(c);
            Assert.Equal(Snapshot, Convert.ToInt32(c.ExecuteScalar("SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID", transaction: read)));
            if (end == End.Commit) read.Commit();
            else if (end == End.Rollback) read.Rollback();
            read.Dispose();
        }
        using var next = provider.Connections.Open();
        Assert.Equal(spid, Convert.ToInt32(Scalar(next, "SELECT @@SPID"))); // the same pooled connection
        return Isolation(next);
    }

    [DbTheory]
    [InlineData(End.Commit)]
    [InlineData(End.Rollback)]
    [InlineData(End.Dispose)]
    public void Isolation_does_not_leak_into_the_next_pooled_connection(End end)
    {
        using var db = new TestDb();
        Assert.Equal(ReadCommitted, IsolationAfter(db, end));
    }

    [DbFact]
    public void Without_the_reset_the_level_would_leak_which_is_what_the_reset_is_for()
    {
        using var db = new TestDb();
        using var provider = new SqlServerProvider(db.ConnectionString + ";Max Pool Size=1;Pooling=true");
        using (var c = provider.Connections.Open())
        {
            using var raw = c.BeginTransaction(IsolationLevel.Snapshot);
            raw.Commit();
        }
        using var next = provider.Connections.Open();
        Assert.Equal(Snapshot, Isolation(next));
    }

    [DbFact]
    public void A_connection_closed_with_its_snapshot_still_open_is_reset_for_the_next_unit_of_work()
    {
        using var db = new TestDb();
        using var provider = new SqlServerProvider(db.ConnectionString + ";Max Pool Size=1;Pooling=true");
        var c = provider.Connections.Open();
        var spid = Convert.ToInt32(Scalar(c, "SELECT @@SPID"));
        var read = provider.BeginReadTransaction(c);
        Assert.Equal(Snapshot, c.ExecuteScalar<int>("SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID", transaction: read));
        c.Dispose(); // the transaction is neither committed nor rolled back
        using var next = provider.Connections.Open();
        Assert.Equal(spid, Convert.ToInt32(Scalar(next, "SELECT @@SPID")));
        Assert.Equal(ReadCommitted, Isolation(next));
    }

    [DbFact]
    public void Every_connection_of_a_larger_pool_is_reset()
    {
        using var db = new TestDb();
        using var provider = new SqlServerProvider(db.ConnectionString + ";Max Pool Size=8;Pooling=true");
        var open = Enumerable.Range(0, 4).Select(_ => provider.Connections.Open()).ToList();
        var spids = open.Select(c => Convert.ToInt32(Scalar(c, "SELECT @@SPID"))).ToList();
        foreach (var c in open)
        {
            using var read = provider.BeginReadTransaction(c);
            read.Commit();
        }
        foreach (var c in open) c.Dispose();

        var again = Enumerable.Range(0, 4).Select(_ => provider.Connections.Open()).ToList();
        try
        {
            Assert.Equal(spids.Order(), again.Select(c => Convert.ToInt32(Scalar(c, "SELECT @@SPID"))).Order());
            Assert.All(again, c => Assert.Equal(ReadCommitted, Isolation(c)));
        }
        finally { foreach (var c in again) c.Dispose(); }
    }
}
