using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>postgresql-dialect "ASCII-only case folding in text matching" through the record service lookup (ADR-0002, design D5).</summary>
public class TextMatchTests
{
    private static readonly AppModel Model = TestSupport.Catalogue();
    private static EntityDef Brand => Model.FindEntity("Catalogue.Brand")!;

    private static List<string> Lookup(PgSchema schema, string q, params string[] brands)
    {
        using (var c = schema.Open())
            QueryAndWriteTests.CreateTables(schema.Provider, c, Brand, Model.FindEntity("Catalogue.Category")!, Model.FindEntity("Catalogue.Product")!);
        var service = new RecordService(schema.Provider, Model);
        foreach (var b in brands)
            Assert.True(service.Create(Brand, System.Text.Json.JsonSerializer.SerializeToElement(new { name = b })).IsValid);
        var r = service.Lookup(Brand, q, null);
        Assert.True(r.IsValid);
        Assert.Equal(r.Items.Count, r.Total);
        return r.Items.Select(i => i.Display).ToList();
    }

    [PostgresFact]
    public void Ascii_letters_ignore_case()
    {
        using var schema = new PgSchema();
        var found = Lookup(schema, "lum", "Lumen", "LUMINA", "Sonora");
        // Both are returned; their order follows the server's collation (see notes: en_US gives Lumen, LUMINA; SQLite BINARY gives LUMINA, Lumen).
        Assert.Equal(["LUMINA", "Lumen"], found.Order(StringComparer.Ordinal).ToList());
    }

    [PostgresFact]
    public void Non_ascii_letters_keep_case()
    {
        using var schema = new PgSchema();
        Assert.Equal(["ärger"], Lookup(schema, "är", "Ärger", "ärger"));
    }

    [PostgresFact]
    public void Non_ascii_query_letter_does_not_match_other_case()
    {
        using var schema = new PgSchema();
        Assert.Equal(["Ärger"], Lookup(schema, "Är", "Ärger", "ärger"));
    }

    [PostgresFact]
    public void Wildcards_are_literal()
    {
        using var schema = new PgSchema();
        // q=50%25 in the URL is the value "50%".
        Assert.Equal(["50% off"], Lookup(schema, "50%", "50% off", "500 off"));
    }

    [PostgresFact]
    public void Underscore_and_backslash_are_literal()
    {
        using var schema = new PgSchema();
        Assert.Equal(["a_b"], Lookup(schema, "a_b", "a_b", "axb"));
        using var other = new PgSchema();
        Assert.Equal(["a\\b"], Lookup(other, "a\\b", "a\\b", "ab", "a/b"));
    }
}
