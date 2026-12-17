using Karu.Data.Query;
using Karu.Data.SqlKata;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>Server-free tests of the SQL Server arm of the query compiler (text match and parameter limit).</summary>
public class SqlServerCompilerTests
{
    private static readonly ResolvedField NameField = new("name", "t0", "name", Field("name", FieldType.String), "c0");

    private static ResolvedQuery Query(RCondition where) =>
        new("product", "t0", [NameField], [], where, [], null, null);

    private static ResolvedQuery TextQuery(Op op, string pattern) => Query(new RCompare(NameField, op, pattern));

    private static ResolvedQuery InQuery(int values) =>
        Query(new RCompare(NameField, Op.In, Enumerable.Range(0, values).Select(i => (object)$"v{i}").ToList()));

    [Fact]
    public void Contains_compiles_to_translate_like_escape()
    {
        var compiled = new SqlKataQueryCompiler(KataDialect.SqlServer).Compile(TextQuery(Op.Contains, LikePattern.Contains("Ab")));
        const string expected = "translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\\'";
        Assert.Contains(expected, compiled.Data.Sql, StringComparison.Ordinal);
        Assert.Contains(expected, compiled.Count.Sql, StringComparison.Ordinal);
        Assert.Equal("%ab%", compiled.Data.Parameters["p0"]);
    }

    [Fact]
    public void Starts_with_binds_a_lowered_pattern()
    {
        var compiled = new SqlKataQueryCompiler(KataDialect.SqlServer).Compile(TextQuery(Op.StartsWith, LikePattern.StartsWith("ÄBc")));
        Assert.Equal("Äbc%", compiled.Data.Parameters["p0"]);
    }

    [Fact]
    public void Special_characters_bind_escaped_including_the_open_bracket()
    {
        var compiled = new SqlKataQueryCompiler(KataDialect.SqlServer).Compile(TextQuery(Op.Contains, LikePattern.Contains("[%_\\")));
        Assert.Equal("%\\[\\%\\_\\\\%", compiled.Data.Parameters["p0"]);
        Assert.Equal("%\\[\\%\\_\\\\%", compiled.Count.Parameters["p0"]);
    }

    [Fact]
    public void Close_bracket_is_not_escaped()
    {
        var compiled = new SqlKataQueryCompiler(KataDialect.SqlServer).Compile(TextQuery(Op.Contains, LikePattern.Contains("a]b")));
        Assert.Equal("%a]b%", compiled.Data.Parameters["p0"]);
    }

    [Theory]
    [InlineData(KataDialect.Sqlite)]
    [InlineData(KataDialect.PostgreSql)]
    public void Other_dialects_do_not_escape_the_open_bracket(KataDialect dialect)
    {
        var compiled = new SqlKataQueryCompiler(dialect).Compile(TextQuery(Op.Contains, LikePattern.Contains("[")));
        Assert.Equal("%[%", compiled.Data.Parameters["p0"]);
    }

    [Fact]
    public void In_over_the_limit_throws_naming_needed_and_limit()
    {
        var ex = Assert.Throws<TooManyValuesException>(() =>
            new SqlKataQueryCompiler(KataDialect.SqlServer, maxParameters: 10).Compile(InQuery(11)));
        Assert.Equal(11, ex.Needed);
        Assert.Equal(10, ex.Limit);
        Assert.Equal(
            "This request needs 11 values in one database statement, but SQL Server accepts at most 10; send fewer records or values at once.",
            ex.Message);
    }

    [Fact]
    public void In_at_the_limit_compiles()
    {
        var compiled = new SqlKataQueryCompiler(KataDialect.SqlServer, maxParameters: 10).Compile(InQuery(10));
        Assert.Equal(10, compiled.Data.Parameters.Count);
    }

    [Fact]
    public void Paging_bindings_count_towards_the_limit()
    {
        var rq = InQuery(10) with { Limit = 5, Offset = 0 };
        var ex = Assert.Throws<TooManyValuesException>(() =>
            new SqlKataQueryCompiler(KataDialect.SqlServer, maxParameters: 10).Compile(rq));
        Assert.Equal(12, ex.Needed);
    }

    [Fact]
    public void Without_a_limit_five_thousand_values_compile()
    {
        var compiled = new SqlKataQueryCompiler(KataDialect.SqlServer).Compile(InQuery(5000));
        Assert.Equal(5000, compiled.Data.Parameters.Count);
        Assert.Equal(5000, compiled.Count.Parameters.Count);
    }
}
