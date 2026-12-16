using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>ASCII-only case folding in text matching on each provider, through the record service lookup (ADR-0002, design D5).</summary>
public class TextMatchTests
{
    private static readonly AppModel Model = TestSupport.Catalogue();
    private static EntityDef Brand => Model.FindEntity("Catalogue.Brand")!;

    private static List<string> Lookup(TestDb db, string q, params string[] brands)
    {
        using (var c = db.Open())
            QueryAndWriteTests.CreateTables(db.Provider, c, Brand, Model.FindEntity("Catalogue.Category")!, Model.FindEntity("Catalogue.Product")!);
        var service = new RecordService(db.Provider, Model);
        foreach (var b in brands)
            Assert.True(service.Create(Brand, System.Text.Json.JsonSerializer.SerializeToElement(new { name = b })).IsValid);
        var r = service.Lookup(Brand, q, null);
        Assert.True(r.IsValid);
        Assert.Equal(r.Items.Count, r.Total);
        return r.Items.Select(i => i.Display).ToList();
    }

    [DbFact]
    public void Ascii_letters_ignore_case()
    {
        using var db = new TestDb();
        var found = Lookup(db, "lum", "Lumen", "LUMINA", "Sonora");
        // Both are returned; their order follows the server's collation (it follows each provider's collation).
        Assert.Equal(["LUMINA", "Lumen"], found.Order(StringComparer.Ordinal).ToList());
    }

    [DbFact]
    public void Non_ascii_letters_keep_case()
    {
        using var db = new TestDb();
        Assert.Equal(["ärger"], Lookup(db, "är", "Ärger", "ärger"));
    }

    [DbFact]
    public void Non_ascii_query_letter_does_not_match_other_case()
    {
        using var db = new TestDb();
        Assert.Equal(["Ärger"], Lookup(db, "Är", "Ärger", "ärger"));
    }

    [DbFact]
    public void Wildcards_are_literal()
    {
        using var db = new TestDb();
        // q=50%25 in the URL is the value "50%".
        Assert.Equal(["50% off"], Lookup(db, "50%", "50% off", "500 off"));
    }

    [DbFact]
    public void Underscore_and_backslash_are_literal()
    {
        using var db = new TestDb();
        Assert.Equal(["a_b"], Lookup(db, "a_b", "a_b", "axb"));
        using var other = new TestDb();
        Assert.Equal(["a\\b"], Lookup(other, "a\\b", "a\\b", "ab", "a/b"));
    }
}
