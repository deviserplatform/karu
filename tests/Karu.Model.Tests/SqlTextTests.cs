using Karu.Model.Sql;

namespace Karu.Model.Tests;

/// <summary>The lexical scanner of .sql files (add-sql-queries design D7).</summary>
public class SqlTextTests
{
    static string[] Names(SqlScan s) => s.Identifiers.Select(w => w.Name).ToArray();

    [Fact]
    public void A_semicolon_inside_a_string_or_a_line_comment_does_not_split()
    {
        var s = SqlText.Scan("select 'a;b' as x -- note; here\nfrom catalogue_product");
        var st = Assert.Single(s.Statements);
        Assert.Equal(("select", 1, 1), (st.FirstWord, st.Line, st.Col));
        Assert.Contains("catalogue_product", Names(s));
    }

    [Fact]
    public void A_block_comment_hides_semicolons_identifiers_and_parameters()
    {
        var s = SqlText.Scan("select 1 /* ; delete from catalogue_brand @x\n; */ from catalogue_product");
        Assert.Single(s.Statements);
        Assert.Empty(s.Parameters);
        Assert.DoesNotContain("catalogue_brand", Names(s));
        var w = Assert.Single(s.Identifiers, x => x.Name == "catalogue_product");
        Assert.Equal(2, w.Line);
    }

    [Fact]
    public void Doubled_quotes_escape_in_strings_and_quoted_identifiers()
    {
        var s = SqlText.Scan("select 'it''s; @no catalogue_brand' as \"a\"\"b; c\" from t");
        Assert.Single(s.Statements);
        Assert.Empty(s.Parameters);
        Assert.DoesNotContain("catalogue_brand", Names(s));
        var quoted = Assert.Single(s.Identifiers, x => x.Quoted);
        Assert.Equal("a\"b; c", quoted.Name);
    }

    [Fact]
    public void A_dollar_quoted_body_hides_semicolons_and_parameters()
    {
        var s = SqlText.Scan("select $q$ a; @x catalogue_brand $q$, $$ b; @y $$, @real\nfrom t");
        Assert.Single(s.Statements);
        var p = Assert.Single(s.Parameters);
        Assert.Equal("real", p.Name);
        Assert.DoesNotContain("catalogue_brand", Names(s));
    }

    [Fact]
    public void A_dollar_quote_spans_lines_and_keeps_line_numbers()
    {
        var s = SqlText.Scan("select $t$\nx;\ny\n$t$ from catalogue_product");
        Assert.Equal(4, Assert.Single(s.Identifiers, x => x.Name == "catalogue_product").Line);
    }

    [Fact]
    public void Double_at_and_at_arrow_are_not_parameters()
    {
        var s = SqlText.Scan("select @@rowcount, a @> b, x@y, @minPrice, @_no from t");
        Assert.Equal(["minPrice"], s.Parameters.Select(p => p.Name));
        Assert.DoesNotContain("rowcount", Names(s));
    }

    [Fact]
    public void Parameters_carry_line_and_column()
    {
        var p = Assert.Single(SqlText.Scan("select 1\nwhere a >= @minPrice").Parameters);
        Assert.Equal(("minPrice", 2, 12), (p.Name, p.Line, p.Col));
    }

    [Fact]
    public void A_trailing_semicolon_leaves_one_statement_and_a_second_one_is_found_with_its_line()
    {
        Assert.Single(SqlText.Scan("select 1;\n  ;\n -- done\n").Statements);
        var s = SqlText.Scan("select 1;\n\nDELETE FROM catalogue_product");
        Assert.Equal(2, s.Statements.Count);
        Assert.Equal(("delete", 3, 1), (s.Statements[1].FirstWord, s.Statements[1].Line, s.Statements[1].Col));
    }

    [Fact]
    public void First_word_is_lower_cased_and_a_comment_before_it_is_skipped()
    {
        var st = Assert.Single(SqlText.Scan("-- head\n/* c */ WITH x AS (select 1) select * from x").Statements);
        Assert.Equal(("with", 2, 9), (st.FirstWord, st.Line, st.Col));
        Assert.Equal("(", Assert.Single(SqlText.Scan("(select 1)").Statements).FirstWord);
    }

    [Fact]
    public void Empty_or_comment_only_text_has_no_statement()
    {
        Assert.Empty(SqlText.Scan("").Statements);
        Assert.Empty(SqlText.Scan("-- nothing\n/* here */ ;").Statements);
    }

    [Fact]
    public void Crlf_line_endings_count_one_line_each()
    {
        var s = SqlText.Scan("select 1\r\nfrom catalogue_product\r\nwhere a = @p;\r\nselect 2");
        Assert.Equal(2, Assert.Single(s.Identifiers, x => x.Name == "catalogue_product").Line);
        Assert.Equal(3, Assert.Single(s.Parameters).Line);
        Assert.Equal(4, s.Statements[1].Line);
    }

    [Fact]
    public void Unquoted_identifiers_are_lower_cased_and_quoted_ones_keep_their_case()
    {
        var s = SqlText.Scan("select * from \"catalogue_product\" join CATALOGUE_PRODUCT b join \"CATALOGUE_PRODUCT\" c");
        var tables = s.Identifiers.Where(w => w.Name.Equals("catalogue_product", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal([("catalogue_product", true), ("catalogue_product", false), ("CATALOGUE_PRODUCT", true)],
            tables.Select(w => (w.Name, w.Quoted)));
    }

    [Fact]
    public void Square_brackets_are_not_special_and_numbers_are_no_identifiers()
    {
        var s = SqlText.Scan("select a[1], 1e5, 0x1F, 2.5 from t");
        Assert.Equal(["select", "a", "from", "t"], Names(s));
    }
}
