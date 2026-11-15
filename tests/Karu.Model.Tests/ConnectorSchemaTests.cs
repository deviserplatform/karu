using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Schema part of add-connector-ports group 1: infra/connectors.yaml and the setting forms.</summary>
public class ConnectorSchemaTests
{
    const string Binding = """
        bindings:
          Customers.TaxRegistry:
            adapter: FakeTaxRegistry
            timeout: PT5S
            settings:
              baseUrl: { setting: "TaxRegistry:BaseUrl" }
              apiKey: { secret: TAX_REGISTRY_API_KEY }
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "infra/connectors.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.Connectors));
        return diagnostics;
    }

    static (int Line, int Col) At(string text, string token)
    {
        var offset = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    [Fact]
    public void Sample_binding_loads_schema_part() => Assert.Empty(Check(Binding));

    [Theory]
    [InlineData("settings:\n      baseUrl: { setting: A }")]                  // unquoted, no colon
    [InlineData("settings:\n      baseUrl: { setting: TaxRegistry:BaseUrl }")] // unquoted colon form reads as one value
    [InlineData("settings: {}")]
    public void Valid_variants_pass(string settings)
    {
        var yaml = "bindings:\n  Customers.TaxRegistry:\n    adapter: A\n    " + settings + "\n";
        Assert.Empty(Check(yaml));
    }

    [Fact]
    public void Misspelt_binding_key_lists_the_allowed_keys()
    {
        var yaml = Binding.Replace("timeout:", "timeot:");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal(At(yaml, "timeot"), (d.Line, d.Col));
        Assert.Equal("infra/connectors.yaml", d.File);
        Assert.Contains("unknown key 'timeot'", d.Message);
        Assert.Contains("Did you mean 'timeout'?", d.Message);
        Assert.EndsWith("Allowed keys: adapter, settings, timeout", d.Message);
    }

    [Fact]
    public void Top_level_key_misspelt()
    {
        var yaml = Binding.Replace("bindings:", "binding:");
        var all = Check(yaml);
        Assert.Contains(all, d => d.Code == Codes.UnknownKey && (d.Line, d.Col) == (1, 1) && d.Message.Contains("unknown key 'binding'")
            && d.Message.Contains("Did you mean 'bindings'?"));
        Assert.Contains(all, d => d.Code == Codes.MissingRequired && d.Message.Contains("'bindings'"));
    }

    [Fact]
    public void A_binding_needs_an_adapter()
    {
        var yaml = Binding.Replace("    adapter: FakeTaxRegistry\n", "");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.MissingRequired, d.Code);
        Assert.Contains("missing required key 'adapter'", d.Message);
    }

    [Theory]
    [InlineData("fakeTaxRegistry")]
    [InlineData("Fake-Registry")]
    public void The_adapter_is_a_class_name(string adapter)
    {
        var yaml = Binding.Replace("FakeTaxRegistry", adapter);
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.BadPattern, d.Code);
        Assert.Equal(At(yaml, adapter), (d.Line, d.Col));
    }

    [Fact]
    public void Literal_value_says_what_a_setting_is()
    {
        var yaml = Binding.Replace("""{ setting: "TaxRegistry:BaseUrl" }""", "https://registry.example");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.WrongType, d.Code);
        Assert.Equal(At(yaml, "https://registry.example"), (d.Line, d.Col));
        Assert.Contains("'baseUrl'", d.Message);
        Assert.Contains("{ setting: Name } or { secret: NAME }", d.Message);
        Assert.Contains("literal values are not allowed", d.Message);
        Assert.DoesNotContain("https://registry.example", d.Message);
        Assert.Contains("but is a text value", d.Message);
    }

    [Fact]
    public void Lowercase_secret_name_names_the_pattern()
    {
        var yaml = Binding.Replace("TAX_REGISTRY_API_KEY", "taxKey");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.BadPattern, d.Code);
        Assert.Equal(At(yaml, "taxKey"), (d.Line, d.Col));
        Assert.Contains("'taxKey' does not match the required pattern ^[A-Z][A-Z0-9_]*$", d.Message);
    }

    [Fact]
    public void Both_keys_say_exactly_one()
    {
        var yaml = Binding.Replace("""{ secret: TAX_REGISTRY_API_KEY }""", """{ setting: "A:B", secret: A_B }""");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.OutOfRange, d.Code);
        Assert.Equal(At(yaml, """{ setting: "A:B", """), (d.Line, d.Col));
        Assert.Contains("exactly one of setting or secret", d.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{ value: x }")]
    public void An_empty_or_unknown_setting_form_is_refused(string value)
    {
        var yaml = Binding.Replace("""{ secret: TAX_REGISTRY_API_KEY }""", value);
        Assert.NotEmpty(Check(yaml));
    }

    [Theory]
    [InlineData("TaxRegistry:", "setting")]
    [InlineData(":BaseUrl", "setting")]
    [InlineData("1Tax", "setting")]
    public void A_setting_key_is_names_joined_by_colons(string name, string _)
    {
        var yaml = Binding.Replace("TaxRegistry:BaseUrl", name);
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.BadPattern, d.Code);
    }

    [Fact]
    public void The_timeout_text_is_checked_by_the_rules_not_the_schema() =>
        Assert.Empty(Check(Binding.Replace("PT5S", "PT2M")));

    [Fact]
    public void A_timeout_must_be_text()
    {
        var d = Assert.Single(Check(Binding.Replace("timeout: PT5S", "timeout: [5]")));
        Assert.Equal(Codes.WrongType, d.Code);
    }
}
