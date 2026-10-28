using System.Text.Json;
using Karu.Validator;

namespace Karu.Validator.Tests;

/// <summary>NJsonSchema 11.6.1 silently ignores some keywords that the VS Code YAML extension enforces. Probed in this
/// spike: const, if/then/else, propertyNames, dependencies, dependentRequired all give 0 errors. Using them would make
/// the editor and the CLI disagree, so the schemas must not contain them.</summary>
public class SchemaKeywordTests
{
    static readonly string[] Unsupported =
        ["const", "if", "then", "else", "propertyNames", "dependencies", "dependentRequired", "dependentSchemas",
         "unevaluatedProperties", "unevaluatedItems", "prefixItems", "$defs", "$dynamicRef"];

    // Keys directly under these are names chosen by us, not keywords.
    static readonly string[] NameMaps = ["properties", "patternProperties", "definitions"];

    [Fact]
    public void Schemas_use_only_keywords_both_validators_enforce()
    {
        var found = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Paths.Spike, "schemas"), "*.json"))
            Walk(JsonDocument.Parse(File.ReadAllText(file)).RootElement, Path.GetFileName(file), false, found);
        Assert.Empty(found);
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

    [Fact]
    public void All_schemas_load_and_resolve_the_shared_condition_schema()
    {
        var s = new SchemaCheck(SchemaCheck.DefaultSchemaDir());
        Assert.NotNull(s);
    }
}
