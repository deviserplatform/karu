using System.Text.Json;

namespace Karu.Model.Tests;

/// <summary>NJsonSchema silently ignores some keywords that the VS Code YAML extension enforces (const, if/then/else,
/// propertyNames, dependencies, dependentRequired). Using them would make the editor and the CLI disagree, so the
/// schemas under schemas/ must not contain them.</summary>
public class SchemaKeywordTests
{
    static readonly string[] Unsupported =
        ["const", "if", "then", "else", "propertyNames", "dependencies", "dependentRequired", "dependentSchemas",
         "unevaluatedProperties", "unevaluatedItems", "prefixItems", "$defs", "$dynamicRef"];

    // Keys directly under these are names chosen by us, not keywords.
    static readonly string[] NameMaps = ["properties", "patternProperties", "definitions"];

    public static List<string> Forbidden(string json, string at)
    {
        var found = new List<string>();
        Walk(JsonDocument.Parse(json).RootElement, at, false, found);
        return found;
    }

    [Fact]
    public void Schemas_use_only_keywords_both_validators_enforce()
    {
        var files = Directory.GetFiles(TestPaths.Schemas, "*.json");
        Assert.Equal(10, files.Length);
        Assert.Equal(["app", "connectors", "datasources", "identity", "jobs", "manifest", "notifications", "scenarios", "storage", "ui"],
            files.Select(f => Path.GetFileName(f).Replace(".schema.json", "")).Order(StringComparer.Ordinal));
        var found = files.SelectMany(f => Forbidden(File.ReadAllText(f), Path.GetFileName(f))).ToList();
        Assert.True(found.Count == 0, "forbidden keywords: " + string.Join(", ", found));
    }

    [Fact]
    public void Guard_fails_when_const_is_inserted_into_a_schema()
    {
        var clean = File.ReadAllText(Path.Combine(TestPaths.Schemas, "manifest.schema.json"));
        Assert.Empty(Forbidden(clean, "manifest.schema.json"));
        const string top = "\"type\": \"object\",";
        var at = clean.IndexOf(top, StringComparison.Ordinal) + top.Length;
        var tampered = clean.Insert(at, " \"const\": {},");
        var found = Assert.Single(Forbidden(tampered, "manifest.schema.json"));
        Assert.Equal("manifest.schema.json/const", found);
    }

    [Fact]
    public void A_property_named_const_is_not_a_keyword()
    {
        Assert.Empty(Forbidden("""{"properties":{"const":{"type":"string"}}}""", "x.json"));
    }

    [Fact]
    public void Embedded_schemas_are_the_files_under_schemas()
    {
        foreach (var name in new[] { "manifest", "app", "datasources", "ui", "identity", "notifications", "connectors", "jobs", "scenarios", "storage" })
        {
            var file = File.ReadAllText(Path.Combine(TestPaths.Schemas, name + ".schema.json"));
            Assert.Equal(file, Schema.SchemaCheck.ReadEmbedded(name + ".schema.json"));
        }
    }

    /// <summary>The manifest's application types (add-model-format design D5) use a copy of the app schema's
    /// fieldType definition, since the embedded schemas load without a document path for a cross-file $ref.</summary>
    [Fact]
    public void Manifest_types_use_the_app_schemas_field_type_definition()
    {
        JsonElement Definition(string name) =>
            JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Schemas, name + ".schema.json"))).RootElement.GetProperty("definitions").GetProperty("fieldType");
        Assert.Equal(Definition("app").GetRawText(), Definition("manifest").GetRawText());
    }

    static void Walk(JsonElement e, string at, bool namesOnly, List<string> found)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
            {
                if (!namesOnly && Unsupported.Contains(p.Name)) found.Add($"{at}/{p.Name}");
                Walk(p.Value, $"{at}/{p.Name}", !namesOnly && NameMaps.Contains(p.Name), found);
            }
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var i in e.EnumerateArray()) Walk(i, at, false, found);
    }
}
