using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "ASCII-only case folding in SQL Server text matching" on a real database, through the record service
/// lookup (design D9, ADR-0002). The columns are BIN2, so only ASCII letters are folded, and the pattern characters are literal.</summary>
public class TextMatchTests
{
    private static readonly EntityDef Brand = G5Models.Brand();

    private static List<string> Lookup(TestDb db, string q, params string[] brands)
    {
        using (var c = db.Open()) G5Models.CreateTables(db.Provider, c, Brand);
        var service = new RecordService(db.Provider, G5Models.Model(Brand));
        foreach (var b in brands)
        {
            var created = service.Create(Brand, G5Models.Body(("name", b)));
            Assert.True(created.IsValid, string.Join("; ", created.Errors));
        }
        var result = service.Lookup(Brand, q, null);
        Assert.True(result.IsValid);
        Assert.Equal(result.Items.Count, result.Total);
        return result.Items.Select(i => i.Display).Order(StringComparer.Ordinal).ToList();
    }

    [DbFact]
    public void Ascii_letters_ignore_case()
    {
        using var db = new TestDb();
        Assert.Equal(["LUMINA", "Lumen"], Lookup(db, "lum", "Lumen", "LUMINA", "Sonora"));
    }

    [DbFact]
    public void Non_ascii_letters_keep_case()
    {
        using var db = new TestDb();
        Assert.Equal(["ärger"], Lookup(db, "är", "Ärger", "ärger"));
    }

    [DbFact]
    public void A_non_ascii_query_letter_does_not_match_the_other_case()
    {
        using var db = new TestDb();
        Assert.Equal(["Ärger"], Lookup(db, "Är", "Ärger", "ärger"));
    }

    [DbFact]
    public void Brackets_are_literal()
    {
        using var db = new TestDb();
        // 'a[1' opens a character class unless the bracket is escaped; the match is the text, not a class.
        Assert.Equal(["a[1]"], Lookup(db, "a[1", "a[1]", "a1", "b1"));
    }

    [DbFact]
    public void A_character_class_in_the_query_matches_only_itself()
    {
        using var db = new TestDb();
        Assert.Equal(["[ab]"], Lookup(db, "[ab]", "a", "b1", "[ab]"));
    }

    [DbFact]
    public void A_closing_bracket_alone_needs_no_escape()
    {
        using var db = new TestDb();
        Assert.Equal(["x]y"], Lookup(db, "]", "x]y", "xy"));
    }

    [DbFact]
    public void Wildcards_are_literal()
    {
        using var db = new TestDb();
        Assert.Equal(["50% off"], Lookup(db, "50%", "50% off", "500 off"));
    }

    [DbFact]
    public void An_underscore_and_a_backslash_are_literal()
    {
        using var db = new TestDb();
        Assert.Equal(["a_b"], Lookup(db, "a_b", "a_b", "axb"));
        using var other = new TestDb();
        Assert.Equal(["a\\b"], Lookup(other, "a\\b", "a\\b", "ab", "a/b"));
    }

    [DbFact]
    public void Trailing_spaces_in_the_query_are_significant_for_contains()
    {
        using var db = new TestDb();
        Assert.Equal(["a b"], Lookup(db, "a ", "a b", "ab"));
    }

    [DbFact]
    public void The_text_column_keeps_its_binary_collation_while_matching()
    {
        using var db = new TestDb();
        // Equal text is found by its own case only in a comparison; the lookup folds ASCII, never the column.
        Assert.Equal(["Lumen"], Lookup(db, "UM", "Lumen"));
        using var c = db.Open();
        Assert.Equal("Latin1_General_100_BIN2", TestSupport.Scalar(c, "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_brand') AND name = 'name'"));
        Assert.Equal(0, TestSupport.Scalar(c, "SELECT COUNT(*) FROM catalogue_brand WHERE name = N'lumen'"));
    }
}
