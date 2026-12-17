using Karu.Data.Dialect;

namespace Karu.Data.SqlServer.Tests.Migrations;

/// <summary>Design D14: <see cref="SqlServerMigrationSessionSql.Batches"/> splits at a line holding only GO, outside strings,
/// identifiers and comments. No server needed.</summary>
public class BatchSplitterTests
{
    private static IReadOnlyList<string> Split(string script) => new SqlServerMigrationSessionSql().Batches(script);

    private static string[] Trimmed(string script) => [.. Split(script).Select(b => b.Trim())];

    [Fact]
    public void A_script_without_go_is_one_batch_as_written()
    {
        const string script = "CREATE TABLE a (id int);\nINSERT INTO a VALUES (1);\n";
        Assert.Equal([script], Split(script));
    }

    [Theory]
    [InlineData("GO")]
    [InlineData("go")]
    [InlineData("Go")]
    [InlineData("gO")]
    [InlineData("  GO")]
    [InlineData("GO   ")]
    [InlineData("\t go \t")]
    [InlineData("GO\r")]
    public void Go_in_any_case_with_surrounding_spaces_splits(string goLine)
    {
        Assert.Equal(["SELECT 1;", "SELECT 2;"], Trimmed($"SELECT 1;\n{goLine}\nSELECT 2;"));
    }

    [Fact]
    public void Crlf_line_endings_split()
    {
        Assert.Equal(["SELECT 1;", "SELECT 2;"], Trimmed("SELECT 1;\r\nGO\r\nSELECT 2;\r\n"));
    }

    [Fact]
    public void A_go_line_ends_the_batch_at_the_start_of_the_script_and_at_its_end()
    {
        Assert.Equal(["SELECT 1;"], Trimmed("GO\nSELECT 1;\nGO"));
    }

    [Fact]
    public void Go_that_is_not_alone_on_its_line_does_not_split()
    {
        const string script = "SELECT 1 AS go;\nSELECT 2 -- GO\nGOTO x\nGO_ON\nSELECT 3 GO\n";
        Assert.Equal([script], Split(script));
    }

    [Fact]
    public void Go_inside_a_multi_line_string_does_not_split()
    {
        const string script = "INSERT INTO t VALUES (N'first\nGO\nlast');";
        Assert.Equal([script], Split(script));
        Assert.Equal([script, "SELECT 1;"], Trimmed(script + "\nGO\nSELECT 1;"));
    }

    [Fact]
    public void A_doubled_quote_stays_inside_the_string_and_an_n_prefix_is_a_string()
    {
        const string first = "INSERT INTO t VALUES (N'it''s\nGO\nstill''', 'x''''\ngo\n');";
        Assert.Equal([first, "SELECT 2;"], Trimmed(first + "\nGO\nSELECT 2;"));
    }

    [Fact]
    public void Go_inside_a_double_quoted_or_bracketed_identifier_does_not_split()
    {
        const string quoted = "SELECT 1 AS \"a\nGO\nb\";";
        const string bracketed = "SELECT 1 AS [a\nGO\nb];";
        const string tricky = "SELECT 1 AS [GO], 2 AS [x]]\nGO\ny];";
        Assert.Equal([quoted], Split(quoted));
        Assert.Equal([bracketed], Split(bracketed));
        Assert.Equal([tricky], Split(tricky));
        Assert.Equal(["SELECT 1 AS [GO];", "SELECT 2;"], Trimmed("SELECT 1 AS [GO];\nGO\nSELECT 2;"));
    }

    [Fact]
    public void Go_inside_a_line_comment_does_not_split_and_the_comment_ends_at_the_line_end()
    {
        const string script = "SELECT 1; -- note\n-- GO\nSELECT 2;";
        Assert.Equal([script], Split(script));
        Assert.Equal(["SELECT 1; -- note", "SELECT 2;"], Trimmed("SELECT 1; -- note\nGO\nSELECT 2;"));
        // A quote inside a comment opens no string.
        Assert.Equal(["SELECT 1; -- it's", "SELECT 2;"], Trimmed("SELECT 1; -- it's\nGO\nSELECT 2;"));
    }

    [Fact]
    public void Go_inside_a_block_comment_does_not_split_and_block_comments_nest()
    {
        const string simple = "SELECT 1; /* a\nGO\nb */ SELECT 2;";
        const string nested = "SELECT 1; /* a /* inner\nGO\n*/ still\nGO\ncomment */ SELECT 2;";
        Assert.Equal([simple], Split(simple));
        Assert.Equal([nested], Split(nested));
        // After the nested comment closes, GO splits again.
        Assert.Equal([nested.TrimEnd(), "SELECT 3;"], Trimmed(nested + "\nGO\nSELECT 3;"));
        // A quote inside a comment opens no string.
        Assert.Equal(["/* it's */ SELECT 1;", "SELECT 2;"], Trimmed("/* it's */ SELECT 1;\nGO\nSELECT 2;"));
    }

    [Fact]
    public void Empty_batches_are_dropped()
    {
        Assert.Equal(["SELECT 1;", "SELECT 2;"], Trimmed("GO\n\nGO\nSELECT 1;\nGO\n  \nGO\nGO\nSELECT 2;\nGO\n"));
        Assert.Empty(Split(""));
        Assert.Empty(Split("  \n\nGO\n"));
        Assert.Empty(Split("GO"));
    }

    [Fact]
    public void Go_with_a_count_is_refused_with_its_line_number()
    {
        var e = Assert.Throws<MigrationScriptException>(() => Split("SELECT 1;\nGO\nSELECT 2;\n\n  go 2\nSELECT 3;"));
        Assert.Equal(5, e.Line);
        Assert.StartsWith("line 5: GO with a count", e.Message);
    }

    [Fact]
    public void The_line_number_counts_lines_inside_strings_and_comments()
    {
        var e = Assert.Throws<MigrationScriptException>(() => Split("SELECT 'a\nb\nc'; /* x\ny */\n-- c\nGO 10\n"));
        Assert.Equal(6, e.Line);
    }

    [Fact]
    public void Go_with_a_count_inside_a_string_or_comment_is_not_refused()
    {
        const string script = "SELECT 'a\nGO 2\nb'; /*\nGO 3\n*/";
        Assert.Equal([script], Split(script));
    }

    [Fact]
    public void Nothing_runs_around_a_script()
    {
        var session = new SqlServerMigrationSessionSql();
        Assert.Null(session.BeforeScript);
        Assert.Null(session.ForeignKeyCheck);
        Assert.Null(session.AfterScript);
    }
}
