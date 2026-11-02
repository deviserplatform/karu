using Karu.Data.Migrations;

namespace Karu.Data.Tests.Migrations;

/// <summary>Design D10: where <c>karu_review(</c> counts as a call.</summary>
public class ReviewPlaceholderTests
{
    private static string Script(params (int Line, string Text)[] lines)
    {
        var all = Enumerable.Range(1, 20).Select(n => $"SELECT {n};").ToArray();
        foreach (var (line, text) in lines) all[line - 1] = text;
        return string.Join("\n", all) + "\n";
    }

    [Fact]
    public void Name_is_the_generated_function_name() => Assert.Equal("karu_review", ReviewPlaceholder.Name);

    [Fact]
    public void Call_on_line_9_is_found()
    {
        var text = Script((9, "UPDATE \"t\" SET \"x\" = karu_review('Catalogue.Product.ean: value for existing rows');"));
        Assert.Equal([9], ReviewPlaceholder.Find(text));
    }

    [Fact]
    public void Script_without_calls_gives_nothing() => Assert.Empty(ReviewPlaceholder.Find(Script()));

    [Fact]
    public void Call_in_a_line_comment_is_ignored() =>
        Assert.Empty(ReviewPlaceholder.Find(Script((9, "-- karu_review('Catalogue.Product.ean: reviewed')"))));

    [Fact]
    public void Call_in_a_trailing_line_comment_is_ignored() =>
        Assert.Empty(ReviewPlaceholder.Find(Script((9, "UPDATE \"t\" SET \"x\" = 1; -- was karu_review('x')"))));

    [Fact]
    public void Call_inside_a_block_comment_over_several_lines_is_ignored()
    {
        var text = Script((8, "/* reviewed:"), (9, "   karu_review('Catalogue.Product.ean: value for existing rows')"),
            (10, "   replaced below */ SELECT 10;"));
        Assert.Empty(ReviewPlaceholder.Find(text));
    }

    [Fact]
    public void Line_numbers_after_a_block_comment_stay_right()
    {
        var text = Script((8, "/* one"), (9, "two */"), (12, "SELECT karu_review('x', 1);"));
        Assert.Equal([12], ReviewPlaceholder.Find(text));
    }

    [Fact]
    public void Call_inside_a_string_literal_is_ignored() =>
        Assert.Empty(ReviewPlaceholder.Find(Script((9, "INSERT INTO \"notes\" (\"text\") VALUES ('karu_review(');"))));

    [Fact]
    public void Literal_with_doubled_quote_does_not_hide_a_later_call() =>
        Assert.Equal([9], ReviewPlaceholder.Find(Script((9, "SELECT 'it''s', karu_review('x');"))));

    [Fact]
    public void Two_calls_on_lines_9_and_14_are_both_found()
    {
        var text = Script((9, "SELECT karu_review('a');"), (14, "SELECT karu_review('b', \"x\");"));
        Assert.Equal([9, 14], ReviewPlaceholder.Find(text));
    }

    [Fact]
    public void Two_calls_on_one_line_give_the_line_once() =>
        Assert.Equal([9], ReviewPlaceholder.Find(Script((9, "SELECT karu_review('a'), karu_review('b');"))));

    [Fact]
    public void Longer_identifier_ending_in_the_name_is_not_a_call() =>
        Assert.Empty(ReviewPlaceholder.Find(Script((9, "SELECT my_karu_review('a');"))));

    [Fact]
    public void Crlf_line_endings_count_lines_the_same() =>
        Assert.Equal([3], ReviewPlaceholder.Find("SELECT 1;\r\nSELECT 2;\r\nSELECT karu_review('a');\r\n"));
}
