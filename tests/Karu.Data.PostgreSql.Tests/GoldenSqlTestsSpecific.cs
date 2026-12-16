using Karu.Data.Query;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

public class GoldenSqlTestsSpecific
{
    [Fact]
    public void Text_match_folds_ascii_only_and_binds_the_lowered_pattern()
    {
        using var provider = new PostgreSqlProvider(null);
        var model = Catalogue();
        var compiled = provider.QueryCompiler.Compile(QueryResolver.Lookup(model.FindEntity("Catalogue.Brand")!, "ÄrLU_M", "10").Query!);
        Assert.Contains("translate(\"t0\".\"name\", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\\'", compiled.Data.Sql);
        Assert.Equal("%Ärlu\\_m%", compiled.Data.Parameters["p0"]);
    }
}
