using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.SqlKata;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalPendingQueryTests
{
    [PostgresFact]
    public void Resolver_snapshot_remains_eligible_for_a_configured_persisted_actor_when_ordinary_checks_are_off()
    {
        using var h = new ApprovalDecisionFixture(resolver: true); var request = h.Start();
        h.Configure(h.SignedIn[0].Subject); // Current identity with no roles; selection was frozen by the resolver.
        var service = new ApprovalPendingService(h.Provider, h.Model with { Roles = [] }, h.Runtime);
        var page = service.List(new Caller(h.SignedIn[0].DisplayName, new HashSet<string>(["Forged"])));
        var item = Assert.Single(page.Items); Assert.Equal(request, item.RequestId); Assert.Equal(1, page.Total);
        Assert.Equal(h.Assignments(request).Single(a => a.ApproverId == h.SignedIn[0].Id).Id, item.AssignmentId);
        var error = Assert.Throws<ApprovalDecisionException>(() => service.List(Caller.Unrestricted with { Name = h.SignedIn[0].DisplayName }));
        Assert.Equal(ApprovalDecisionError.Unauthenticated, error.Error);
        using var c = h.Open(); Assert.Equal(2, c.ExecuteScalar<int>("SELECT count(*) FROM karu_user"));
    }

    [PostgresFact]
    public void Forged_caller_roles_do_not_restore_a_revoked_snapshot_role()
    {
        using var h = new ApprovalDecisionFixture(); h.Start(); h.Configure(h.SignedIn[0].Subject, "Reader");
        var page = new ApprovalPendingService(h.Provider, h.Model, h.Runtime).List(h.CallerFor());
        Assert.Empty(page.Items); Assert.Equal(0, page.Total);
    }

    [PostgresFact]
    public async Task Reader_keeps_one_snapshot_while_a_separate_real_writer_settles_the_request()
    {
        using var h = new ApprovalDecisionFixture(); var request = h.Start();
        using var reader = h.Open(); using var snapshot = h.Provider.BeginReadTransaction(reader);
        Assert.Equal("Pending", h.Repository.GetRequest(reader, snapshot, request)!.Status);
        using var staged = new ManualResetEventSlim(); using var committed = new ManualResetEventSlim();
        var writer = Task.Run(() =>
        {
            using var c = h.Open(); using var t = h.Provider.BeginWriteTransaction(c, ApprovalRuntimeContext.GateTimeout);
            Assert.True(h.Repository.TransitionRequest(c, t, request, "Pending", "Cancelled", DateTime.UtcNow));
            staged.Set(); t.Commit(); committed.Set();
        });
        try
        {
            Assert.True(staged.Wait(TimeSpan.FromSeconds(5)));
            if (h.Provider.Name == "postgresql") Assert.True(committed.Wait(TimeSpan.FromSeconds(5)));
            Assert.Equal("Pending", h.Repository.GetRequest(reader, snapshot, request)!.Status);
        }
        finally { snapshot.Dispose(); }
        await writer.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Cancelled", h.Request(request).Status);
    }

    [Fact]
    public void Both_dialects_compile_bound_shared_predicates_and_deterministic_paging_without_platform_entity_models()
    {
        var entity = new EntityDef("catalogue", "Product", []);
        foreach (var dialect in new[] { KataDialect.Sqlite, KataDialect.PostgreSql })
        {
            var compiler = new SqlKataQueryCompiler(dialect);
            var query = new ApprovalPendingQuery(4_294_967_300L, ["Manager' OR 1=1--"], [entity], 2, 7);
            var data = compiler.Compile(query); var count = compiler.Compile(query with { Count = true });
            foreach (var sql in new[] { data, count })
            {
                Assert.DoesNotContain("Manager' OR 1=1--", sql.Sql); Assert.Contains("Manager' OR 1=1--", sql.Parameters.Values);
                Assert.Contains(4_294_967_300L, sql.Parameters.Values); Assert.Contains("EXISTS", sql.Sql, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("catalogue_product", sql.Sql); Assert.Contains("deleted_at", sql.Sql);
                Assert.Contains("approver_kind", sql.Sql); Assert.Contains("approver_role", sql.Sql);
                Assert.DoesNotContain("model_commit\" =", sql.Sql); // Changed commits are not an eligibility filter.
            }
            Assert.Contains("ORDER BY", data.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("requested_at", data.Sql); Assert.Contains("COUNT", count.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("OFFSET", count.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ORDER BY", count.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("1 = 0", compiler.Compile(query with { ReadableEntities = [] }).Sql);
            Assert.Contains("1 = 0", compiler.Compile(query with { Page = int.MaxValue, Size = 100 }).Sql);
        }
    }
}
