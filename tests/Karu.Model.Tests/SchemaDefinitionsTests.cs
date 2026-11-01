using System.Text.Json.Nodes;

namespace Karu.Model.Tests;

/// <summary>ui.schema.json carries verbatim copies of the ADR-0002 condition definitions of app.schema.json (the
/// embedded loader resolves no $ref across files). This test keeps the copy from drifting (add-views D2).</summary>
public class SchemaDefinitionsTests
{
    static readonly string[] Shared =
        ["condition", "all", "any", "not", "compare", "inList", "isNull", "shorthand", "scalar", "param", "path"];

    static string Read(string name) => File.ReadAllText(Path.Combine(TestPaths.Schemas, name + ".schema.json"));

    /// <summary>The shared definition names that are missing from either file or differ between them.</summary>
    public static List<string> Differences(string appJson, string uiJson)
    {
        var app = JsonNode.Parse(appJson)!["definitions"]!.AsObject();
        var ui = JsonNode.Parse(uiJson)!["definitions"]!.AsObject();
        return Shared.Where(n => app[n] is null || ui[n] is null || !JsonNode.DeepEquals(app[n], ui[n])).ToList();
    }

    [Fact]
    public void Ui_schema_condition_definitions_equal_the_app_schema()
    {
        var diff = Differences(Read("app"), Read("ui"));
        Assert.True(diff.Count == 0, "definitions differ between app.schema.json and ui.schema.json: " + string.Join(", ", diff));
    }

    [Fact]
    public void A_planted_difference_is_caught()
    {
        var ui = Read("ui");
        var tampered = ui.Replace("\"enum\": [\"eq\", \"ne\", \"lt\", \"le\", \"gt\", \"ge\", \"contains\", \"startsWith\"]",
            "\"enum\": [\"eq\", \"ne\", \"lt\", \"le\", \"gt\", \"ge\", \"contains\"]");
        Assert.NotEqual(ui, tampered);
        Assert.Equal(["compare"], Differences(Read("app"), tampered));
    }

    [Fact]
    public void A_missing_copy_is_caught()
    {
        var ui = JsonNode.Parse(Read("ui"))!;
        ui["definitions"]!.AsObject().Remove("param");
        Assert.Equal(["param"], Differences(Read("app"), ui.ToJsonString()));
    }
}
