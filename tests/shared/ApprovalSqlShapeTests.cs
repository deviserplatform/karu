using Karu.Data.Platform;

namespace Karu.Tests;

public sealed class ApprovalSqlShapeTests
{
    [Fact]
    public void Approval_reads_and_guarded_updates_use_fixed_identifiers_and_parameterized_values()
    {
        var provider = Dialect.OfflineProvider();
        using var owner = provider as IDisposable;
        const string hostile = "x' OR 1=1 --";
        var read = provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.ApprovalAssignment,
            [PlatformColumn.Id, PlatformColumn.Comment], PlatformColumn.StepId, 123L,
            [(PlatformColumn.Id, false)], 25, [(PlatformColumn.Status, "Pending")]));
        Assert.Contains("karu_approval_assignment", read.Sql);
        Assert.Contains("ORDER BY", read.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(read.Parameters.Values, value => Equals(value, 123L));
        Assert.Contains(read.Parameters.Values, value => Equals(value, "Pending"));
        var update = provider.QueryCompiler.Compile(new PlatformUpdate(PlatformTable.ApprovalAssignment,
            new Dictionary<PlatformColumn, object?> { [PlatformColumn.Status] = "Rejected", [PlatformColumn.Comment] = hostile },
            [(PlatformColumn.Id, 123L), (PlatformColumn.Status, "Pending")]));
        Assert.DoesNotContain(hostile, update.Sql);
        Assert.Contains(update.Parameters.Values, value => Equals(value, hostile));
        Assert.Contains(update.Parameters.Values, value => Equals(value, "Pending"));
        Assert.Contains("WHERE", update.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("status", update.Sql);
        foreach (var table in Enum.GetValues<PlatformTable>())
        {
            var columns = PlatformSchema.ColumnsFor(table);
            var sql = provider.QueryCompiler.Compile(new PlatformQuery(table, columns));
            Assert.Contains(PlatformNames.Name(table), sql.Sql);
            Assert.DoesNotContain("deleted_at", sql.Sql);
        }
    }

    [Fact]
    public void Compiler_rejects_cross_table_columns_unbounded_updates_audit_mutation_and_snapshot_rewrites()
    {
        var provider = Dialect.OfflineProvider();
        using var owner = provider as IDisposable;
        Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.ApprovalRequest, [PlatformColumn.Subject])));
        Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.ApprovalRequest, [PlatformColumn.Id], Conditions: [(PlatformColumn.Subject, "x")])));
        Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.ApprovalRequest, [PlatformColumn.Id], OrderBy: [(PlatformColumn.Subject, false)])));
        Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformUpdate(PlatformTable.ApprovalRequest,
            new Dictionary<PlatformColumn, object?> { [PlatformColumn.Status] = "Cancelled" }, [])));
        Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformUpdate(PlatformTable.ApprovalRequest,
            new Dictionary<PlatformColumn, object?> { [PlatformColumn.ModelCommit] = "rewrite" }, [(PlatformColumn.Status, "Pending")])));
        Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformUpdate(PlatformTable.ApprovalAudit,
            new Dictionary<PlatformColumn, object?> { [PlatformColumn.Comment] = "rewrite" }, [(PlatformColumn.Id, 1L)])));
        Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformUpdate(PlatformTable.ApprovalStep,
            new Dictionary<PlatformColumn, object?>(), [(PlatformColumn.Status, "Waiting")])));
        Assert.Throws<ArgumentOutOfRangeException>(() => provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.ApprovalRequest, [PlatformColumn.Id], Limit: 0)));
    }
}
