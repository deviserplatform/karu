using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

public sealed class PlatformSqlTests
{
    [Fact]
    public void Platform_query_compilation_uses_fixed_tables_and_bound_values()
    {
        using var provider = new PostgreSqlProvider(null);
        var query = provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.User, [PlatformColumn.Id, PlatformColumn.Subject], PlatformColumn.Subject, "dev:O'Reilly"));
        Assert.Contains("karu_user", query.Sql);
        Assert.DoesNotContain("dev:O'Reilly", query.Sql);
        Assert.Contains(query.Parameters.Values, value => Equals(value, "dev:O'Reilly"));
        var insert = provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.User, new Dictionary<string, object?> { ["subject"] = "dev:x" }));
        Assert.Contains("RETURNING id", insert.Sql);
        Assert.DoesNotContain("dev:x", insert.Sql);
        Assert.Contains(insert.Parameters.Values, value => Equals(value, "dev:x"));
        Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert((PlatformTable)999, new Dictionary<string, object?> { ["subject"] = "x" })));
        Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.User, new Dictionary<string, object?> { ["qualified_name"] = "x" })));
        Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.ApprovalDefinition, new Dictionary<string, object?> { ["subject"] = "x" })));
    }
}
