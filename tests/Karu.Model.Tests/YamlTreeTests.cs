using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Newtonsoft.Json.Linq;

namespace Karu.Model.Tests;

public class YamlTreeTests
{
    // Every node keeps file, line and column, including keys, scalars inside flow mappings and list items.
    const string Yaml =
        "entities:\n" +                                              // line 1
        "  Order:\n" +                                               // line 2
        "    fields:\n" +                                            // line 3
        "      number: { type: string, max: 20 }\n" +                // line 4
        "      status: { type: enum, values: [Draft, Submitted] }\n" + // line 5
        "stateMachines:\n" +                                         // line 6
        "  Order.status:\n" +                                        // line 7
        "    Draft:\n" +                                             // line 8
        "      - Submitted\n";                                       // line 9

    static YamlFile Load(string text, List<Diagnostic> diags) => YamlTreeLoader.LoadText(text, "x.yaml", diags);

    [Fact]
    public void Keys_flow_scalars_and_list_items_have_positions()
    {
        var diags = new List<Diagnostic>();
        var f = Load(Yaml, diags);
        Assert.Empty(diags);
        var root = (YMap)f.Root!;
        var fields = (YMap)((YMap)((YMap)root["entities"]!)["Order"]!)["fields"]!;
        var numberKey = fields.KeyOf("number")!;
        Assert.Equal((4, 7), (numberKey.Line, numberKey.Col));
        var number = (YMap)fields["number"]!;
        Assert.Equal((4, 15), (number.Line, number.Col));
        Assert.Equal((4, 31), (number.KeyOf("max")!.Line, number.KeyOf("max")!.Col));
        Assert.Equal((4, 36), (number["max"]!.Line, number["max"]!.Col));
        var values = (YSeq)((YMap)fields["status"]!)["values"]!;
        Assert.Equal((5, 45), (values.Items[1].Line, values.Items[1].Col));
        var item = ((YSeq)((YMap)((YMap)root["stateMachines"]!)["Order.status"]!)["Draft"]!).Items[0];
        Assert.Equal((9, 9), (item.Line, item.Col));
    }

    [Fact]
    public void Json_pointer_maps_back_to_yaml_line_and_column()
    {
        var f = Load(Yaml, new());
        var max = f.PointerToNode("/entities/Order/fields/number/max")!;
        Assert.Equal((4, 36), (max.Line, max.Col));
        var key = f.PointerToNode("/entities/Order/fields/number/max", key: true)!;
        Assert.Equal((4, 31), (key.Line, key.Col));
        var state = f.PointerToNode("/stateMachines/Order.status/Draft/0")!;
        Assert.Equal((9, 9), (state.Line, state.Col));
        Assert.Null(f.PointerToNode("/entities/Nope"));
    }

    [Fact]
    public void Plain_scalars_follow_yaml_1_2_core_schema()
    {
        var f = Load("a: yes\nb: true\nc: 20\nd: '20'\ne: 1.5\nf: ~\ng: on\n", new());
        var j = (JObject)f.Json!;
        Assert.Equal(JTokenType.String, j["a"]!.Type);
        Assert.Equal(JTokenType.Boolean, j["b"]!.Type);
        Assert.Equal(JTokenType.Integer, j["c"]!.Type);
        Assert.Equal(JTokenType.String, j["d"]!.Type);
        Assert.Equal(JTokenType.Float, j["e"]!.Type);
        Assert.Equal(JTokenType.Null, j["f"]!.Type);
        Assert.Equal(JTokenType.String, j["g"]!.Type);
    }

    [Fact]
    public void Anchors_and_aliases_are_rejected_with_a_location()
    {
        var diags = new List<Diagnostic>();
        Load("a: &x { type: string }\nb: *x\n", diags);
        Assert.Equal(2, diags.Count(d => d.Code == Codes.AnchorOrMerge));
        Assert.Contains(diags, d => d.Line == 1 && d.Col == 4);
        Assert.Contains(diags, d => d.Line == 2 && d.Col == 4);
    }

    [Fact]
    public void Merge_keys_are_rejected()
    {
        var diags = new List<Diagnostic>();
        Load("a: { x: 1 }\nb:\n  <<: { x: 2 }\n", diags);
        var d = Assert.Single(diags);
        Assert.Equal((Codes.AnchorOrMerge, 3, 3), (d.Code, d.Line, d.Col));
    }

    [Fact]
    public void Duplicate_key_is_reported_at_the_second_key()
    {
        var diags = new List<Diagnostic>();
        Load("fields:\n  sku: 1\n  sku: 2\n", diags);
        var d = Assert.Single(diags);
        Assert.Equal((Codes.DuplicateKey, 3, 3), (d.Code, d.Line, d.Col));
        Assert.Contains("line 2", d.Message);
    }

    [Fact]
    public void Tab_indentation_is_reported_at_the_tab()
    {
        var diags = new List<Diagnostic>();
        var f = Load("a:\n\tb: 1\n", diags);
        var d = Assert.Single(diags);
        Assert.Equal((Codes.YamlSyntax, 2, 1), (d.Code, d.Line, d.Col));
        Assert.Null(f.Root);
    }

    [Fact]
    public void Unclosed_flow_sequence_is_a_syntax_error_not_a_crash()
    {
        var diags = new List<Diagnostic>();
        Load("a: [b, c\n", diags);
        Assert.Equal(Codes.YamlSyntax, Assert.Single(diags).Code);
    }

    [Fact]
    public void Second_document_is_rejected()
    {
        var diags = new List<Diagnostic>();
        Load("a: 1\n---\nb: 2\n", diags);
        Assert.Equal(Codes.MultipleDocuments, Assert.Single(diags).Code);
    }
}
