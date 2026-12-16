using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.SqlKata;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

public sealed class ApprovalPendingQueryTestsSpecific
{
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
