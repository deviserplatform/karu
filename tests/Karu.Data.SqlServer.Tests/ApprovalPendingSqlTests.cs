using Karu.Data.Platform;
using Karu.Data.SqlKata;
using Karu.Metamodel;

namespace Karu.Data.SqlServer.Tests;

/// <summary>
/// The SQL Server form of the shared <c>ApprovalEscalationEligibilityTests.Pending_sql_applies_the_source_aware_role_predicate_on_both_dialects</c>.
/// That test asserts double-quoted names, so <c>Dialect.EscalationQueryDialects</c> lists only SQLite and PostgreSQL; the SQL Server
/// compiler brackets its names, and this test checks the same predicate in that form.
/// </summary>
public class ApprovalPendingSqlTests
{
    [Fact]
    public void Pending_sql_applies_the_source_aware_role_predicate_with_bracketed_names()
    {
        var entity = new EntityDef("catalogue", "Product", []);
        var compiled = new SqlKataQueryCompiler(KataDialect.SqlServer).Compile(new ApprovalPendingQuery(7, ["Admin"], [entity], 1, 25));
        var sql = compiled.Sql;
        Assert.Contains("[a].[source]", sql); Assert.Contains("[s].[escalate_role] IN", sql);
        Assert.Contains("[approver_role] IN", sql);
        Assert.Contains("Escalation", compiled.Parameters.Values); Assert.Contains("Approver", compiled.Parameters.Values);
        Assert.True(sql.IndexOf("source", StringComparison.Ordinal) < sql.IndexOf("escalate_role", StringComparison.Ordinal));
    }
}
