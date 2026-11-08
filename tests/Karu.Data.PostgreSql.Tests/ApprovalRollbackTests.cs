using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalRollbackTests
{
    [PostgresTheory]
    [InlineData("input")]
    [InlineData("availability")]
    [InlineData("calculation")]
    [InlineData("rule")]
    [InlineData("handler")]
    [InlineData("handlerException")]
    [InlineData("subscriber")]
    [InlineData("subscriberException")]
    [InlineData("storage")]
    [InlineData("audit")]
    public void Failing_real_completion_rolls_back_every_attempted_effect_preserves_committed_history_and_allows_exact_retry(string failure)
    {
        using var h = new ApprovalDecisionFixture(ApprovalRuleDef.All, maxReason: failure == "input" ? 3 : 2000);
        var id = h.Start();
        var assignments = h.Assignments(id);
        var first = assignments.Single(a => a.ApproverId == h.SignedIn[0].Id);
        var pending = assignments.Single(a => a.ApproverId == h.SignedIn[1].Id);
        Assert.Equal(ApprovalDecisionStatus.Pending, h.Service.Decide(first.Id, "Approved", "earlier committed", h.CallerFor()).Status);
        var earlier = h.Assignments(id).Single(a => a.Id == first.Id);
        var originalPending = h.Assignments(id).Single(a => a.Id == pending.Id);
        var requestBefore = h.Request(id);
        var auditBefore = h.AuditRows(id);
        using (var c = h.Open())
        {
            if (failure == "availability") c.Execute("UPDATE catalogue_product SET name='blocked'");
        }
        if (failure is "storage" or "audit") h.InstallStorageFailure(failure);
        else h.Failure = failure;
        var before = h.Business();
        var comment = failure == "input" ? "too long" : "attempt";
        WriteOutcome? baseline = null;
        Exception? baselineException = null;
        if (failure != "audit") baselineException = Xunit.Record.Exception(() => baseline = h.BaselineFinish(comment));
        h.ResetObservations();
        var terminalWasStaged = false;
        h.WriteObserver = (c, t) => terminalWasStaged |= h.Repository.GetRequest(c, t, id)!.Status == "Approved";
        var error = Xunit.Record.Exception(() => h.Service.Decide(pending.Id, "Approved", comment, h.CallerFor(1)));
        Assert.NotNull(error);
        if (failure is "storage" or "audit")
        {
            var database = Assert.IsType<ApprovalFailedException>(error);
            Assert.IsAssignableFrom<DbException>(database.InnerException);
            Assert.Equal("Approval work failed; nothing was committed.", database.Message);
            Assert.DoesNotContain("private injected", database.Message);
            Assert.True(terminalWasStaged);
        }
        else if (baselineException is ExtensionFailedException ordinaryExtension)
        {
            var extension = Assert.IsType<ExtensionFailedException>(error);
            Assert.Equal(ordinaryExtension.Contract, extension.Contract);
            Assert.Equal(ordinaryExtension.Failure, extension.Failure);
            Assert.Equal(ordinaryExtension.PublicMessage, extension.PublicMessage);
            Assert.DoesNotContain("private", extension.PublicMessage);
        }
        else
        {
            Assert.Null(baselineException);
            Assert.NotNull(baseline);
            Assert.False(baseline.IsOk);
            var refused = Assert.IsType<ApprovalCompletionException>(error);
            Assert.Equal(baseline.Status == WriteStatus.NotAvailable ? ApprovalCompletionStatus.NotAvailable : ApprovalCompletionStatus.Invalid, refused.Status);
            Assert.Equal(baseline.Errors, refused.Errors);
            Assert.NotEmpty(refused.Errors);
            if (failure == "subscriber") Assert.Equal("subscriber", refused.Errors[0].Code);
            if (failure == "rule") Assert.Equal("rule", refused.Errors[0].Code);
            if (failure == "handler") Assert.Equal("handler", refused.Errors[0].Code);
        }
        if (failure is "subscriber" or "subscriberException" or "audit") Assert.Equal(1, h.StagedEffectsObserved);
        if (failure is "input" or "availability") Assert.Empty(h.Invocations);
        if (failure == "calculation") Assert.Single(h.Invocations, c => c.Contract == "Catalogue.Score");
        if (failure is "handler" or "handlerException") Assert.Single(h.Invocations, c => c.Contract == "Catalogue.FinishHandler");
        if (failure is "subscriber" or "subscriberException") Assert.Single(h.Invocations, c => c.Contract == "Catalogue.After");
        Assert.Equal(before, h.Business());
        Assert.Equal(requestBefore, h.Request(id));
        Assert.Equal(earlier, h.Assignments(id).Single(a => a.Id == first.Id));
        Assert.Equal(originalPending, h.Assignments(id).Single(a => a.Id == pending.Id));
        Assert.Equal(auditBefore, h.AuditRows(id));
        using (var c = h.Open())
        using (var t = c.BeginTransaction())
        {
            var step = Assert.Single(h.Repository.Steps(c, t, id));
            Assert.Equal("Active", step.Status);
            Assert.Null(step.CompletedAt);
            t.Rollback();
        }

        h.Failure = "";
        if (failure is "storage" or "audit") h.RemoveStorageFailure();
        if (failure == "availability") { using var c = h.Open(); c.Execute("UPDATE catalogue_product SET name='Original'"); }
        var result = h.Service.Decide(pending.Id, "Approved", "ok", h.CallerFor(1));
        Assert.Equal(ApprovalDecisionStatus.Approved, result.Status);
        Assert.Equal(earlier, h.Assignments(id).Single(a => a.Id == first.Id));
        var committed = h.Business();
        Assert.Equal(("Active", "ok", "manager", 42L, 1), committed);
        var audit = h.AuditRows(id);
        Assert.Equal(auditBefore, audit.Take(auditBefore.Length));
        Assert.Single(audit, r => r.Entry.Action == "CommandExecuted" && r.Entry.CommandName == "Catalogue.Finish");
        Assert.Single(audit, r => r.Entry.Action == "CommandExecuted" && r.Entry.CommandName == "Catalogue.Stamp");
        Assert.Single(audit, r => r.Entry.Action == "RecordCreated");
        Assert.Single(audit, r => r.Entry.Action == "Completed");
        Assert.Equal(2, audit.Count(r => r.Entry.Action == "Decided"));
        Assert.All(audit.Skip(auditBefore.Length), r => Assert.Equal(h.SignedIn[1].Id, r.Entry.ActorId));
    }

    [PostgresFact]
    public void Automatic_completion_still_runs_required_input_validation_and_rolls_back_the_trigger_scope()
    {
        using var h = new ApprovalDecisionFixture(requiredReason: true, autoSkip: true);
        var before = h.Business();
        var error = Assert.Throws<ApprovalCompletionException>(() => h.Start());
        Assert.Equal(ApprovalCompletionStatus.Invalid, error.Status);
        Assert.Contains(error.Errors, e => e.Field == "reason" && e.Code == "required");
        Assert.Equal(before, h.Business());
        using var c = h.Open(); using var t = c.BeginTransaction();
        Assert.Empty(h.Repository.Requests(c, t));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM karu_approval_audit", transaction: t));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM karu_approval_assignment", transaction: t));
        t.Rollback();
    }
    [PostgresFact]
    public void Connection_open_failure_has_the_same_safe_storage_error_and_no_effects()
    {
        using var h = new ApprovalDecisionFixture();
        var id = h.Start();
        var own = h.Assignments(id).Single(a => a.ApproverId == h.SignedIn[0].Id);
        var before = h.AuditRows(id);
        var broken = new BrokenConnections(h.Provider);
        var service = new ApprovalDecisionService(broken, h.Model, h.Runtime, h);
        var failure = Assert.Throws<ApprovalFailedException>(() => service.Decide(own.Id, "Approved", "", h.CallerFor()));
        Assert.IsType<ConnectionFailure>(failure.InnerException);
        Assert.Equal("Approval work failed; nothing was committed.", failure.Message);
        Assert.DoesNotContain("private", failure.Message);
        Assert.Equal("Pending", h.Request(id).Status);
        Assert.Equal(before, h.AuditRows(id));
    }

    private sealed class ConnectionFailure() : DbException("private connection diagnostic");
    private sealed class BrokenFactory : IConnectionFactory
    {
        public DbConnection Open() => throw new ConnectionFailure();
    }
    private sealed class BrokenConnections(IDialectProvider source) : IDialectProvider
    {
        public string Name => source.Name;
        public DialectLimits Limits => source.Limits;
        public IConnectionFactory Connections { get; } = new BrokenFactory();
        public IQueryCompiler QueryCompiler => source.QueryCompiler;
        public IValueConverter Values => source.Values;
        public ITypeMapper Types => source.Types;
        public IDdlGenerator Ddl => source.Ddl;
        public IWriteBuilder Writes => source.Writes;
        public IDbErrorMapper Errors => source.Errors;
        public IJournalSql Journal => source.Journal;
        public IMigrationSessionSql MigrationSession => source.MigrationSession;
        public IPlatformMigrationProvider PlatformMigrations => source.PlatformMigrations;
        public IPlatformSql PlatformSql => source.PlatformSql;
        public DbTransaction BeginWriteTransaction(DbConnection connection, TimeSpan timeout) => source.BeginWriteTransaction(connection, timeout);
        public void RegisterTypeHandlers() => source.RegisterTypeHandlers();
    }

}
