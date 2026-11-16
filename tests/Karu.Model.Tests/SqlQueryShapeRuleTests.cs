using System.Text.RegularExpressions;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>KARU326, the keyword shape of a query (add-sql-queries design D8), and the diagnostic codes this change
/// adds (design D4). The sql-shape-* fixtures' expected.txt pin the exact set of diagnostics.</summary>
public class SqlQueryShapeRuleTests
{
    static Diagnostic Only326(string fixture)
    {
        var d = Assert.Single(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture)).Diagnostics, x => x.Code == Codes.SqlQueryShape);
        Assert.Equal(Severity.Error, d.Severity);
        return d;
    }

    [Fact]
    public void YAML_keyword_on_a_sql_query_is_an_error_at_the_keyword()
    {
        var d = Only326("sql-shape-yaml-key");
        Assert.Equal((16, 5), (d.Line, d.Col));
        Assert.Contains("a sql query orders its rows in the SQL and takes no from, select, where or orderBy", d.Message);
    }

    [Fact]
    public void Sql_keyword_on_a_YAML_query_is_an_error_at_the_keyword()
    {
        var d = Only326("sql-shape-sql-key");
        Assert.Equal((14, 5), (d.Line, d.Col));
        Assert.Contains("columns, reads, unfiltered and maxRows apply to sql queries only", d.Message);
        Assert.Contains("'maxRows'", d.Message);
    }

    [Fact]
    public void A_query_with_neither_from_and_select_nor_sql_is_an_error_at_the_query()
    {
        var d = Only326("sql-shape-neither");
        Assert.Equal((11, 3), (d.Line, d.Col));
        Assert.Contains("needs either from and select, or sql", d.Message);
    }

    [Fact]
    public void From_without_select_is_an_error_at_the_query()
    {
        var d = Only326("sql-shape-from-no-select");
        Assert.Equal((11, 3), (d.Line, d.Col));
        Assert.Contains("has 'from' but no 'select'", d.Message);
    }

    [Fact]
    public void A_well_formed_yaml_query_gives_no_shape_error()
    {
        Assert.DoesNotContain(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "valid")).Diagnostics, d => d.Code == Codes.SqlQueryShape);
    }

    [Theory]
    [InlineData("QueryParam", "KARU325")]
    [InlineData("SqlQueryShape", "KARU326")]
    [InlineData("SqlFile", "KARU327")]
    [InlineData("UiReportGrid", "KARU411")]
    [InlineData("SqlColumns", "KARU713")]
    [InlineData("SqlUnfiltered", "KARU822")]
    [InlineData("SqlPermission", "KARU823")]
    [InlineData("QueryParamNotSupported", "KARU323")]
    [InlineData("StrayFile", "KARU604")]
    public void Every_code_of_the_change_exists_with_a_doc_comment(string name, string code)
    {
        var field = typeof(Codes).GetField(name);
        Assert.NotNull(field);
        Assert.Equal(code, field!.GetRawConstantValue());
        var source = File.ReadAllText(Path.Combine(TestPaths.Fixtures, "..", "..", "..", "src", "Karu.Model", "Diagnostics", "Codes.cs"));
        Assert.Matches(new Regex(@"/// <summary>(?:(?!public const).)*?</summary>\s*public const string " + name + " = \"" + code + "\";", RegexOptions.Singleline), source);
    }

    [Fact]
    public void Changed_doc_comments_describe_the_new_meaning()
    {
        var source = File.ReadAllText(Path.Combine(TestPaths.Fixtures, "..", "..", "..", "src", "Karu.Model", "Diagnostics", "Codes.cs"));
        Assert.DoesNotContain("query parameters are not supported yet", source);
        string Comment(string name) => source[..source.IndexOf("public const string " + name, StringComparison.Ordinal)] is var head
            ? head[head.LastIndexOf("/// <summary>", StringComparison.Ordinal)..] : "";
        Assert.Contains("approval", Comment("QueryParamNotSupported"));
        Assert.Contains("views", Comment("QueryParamNotSupported"));
        Assert.Contains(".sql", Comment("StrayFile"));
    }
}
