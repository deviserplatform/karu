using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Schema part of add-connector-ports group 1: ports and contract <c>uses</c> in *.app.yaml.</summary>
public class PortSchemaTests
{
    const string Ports = """
        ports:
          TaxRegistry:
            kind: connector
            operations:
              Verify:
                input: { taxNumber: string, country: string, billTo: Address }
                output: { valid: bool, taxNumber: string }
              Ping: {}
        contracts:
          CheckTaxNumber: { kind: commandHandler, input: Customer, uses: [TaxRegistry, Orders.Shipping] }
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "customers.app.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.App));
        return diagnostics;
    }

    static (int Line, int Col) At(string text, string token)
    {
        var offset = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    [Fact]
    public void Sample_port_loads_schema_part() => Assert.Empty(Check(Ports));

    [Fact]
    public void Port_without_operations()
    {
        const string yaml = "ports:\n  TaxRegistry:\n    kind: connector\n    operations: {}\n";
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.OutOfRange, d.Code);
        Assert.Equal(At(yaml, "{}"), (d.Line, d.Col));
        Assert.Contains("must not be empty", d.Message);
        Assert.Contains("port 'TaxRegistry'", d.Message);
    }

    [Fact]
    public void Other_port_kind_lists_connector()
    {
        var yaml = Ports.Replace("kind: connector", "kind: dataProvider");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.NotAllowedValue, d.Code);
        Assert.Equal(At(yaml, "dataProvider"), (d.Line, d.Col));
        Assert.Contains("'dataProvider' is not allowed as 'kind'", d.Message);
        Assert.EndsWith("Use one of: connector", d.Message);
    }

    [Fact]
    public void A_port_needs_a_kind()
    {
        var d = Assert.Single(Check(Ports.Replace("    kind: connector\n", "")));
        Assert.Equal(Codes.MissingRequired, d.Code);
        Assert.Contains("missing required key 'kind'", d.Message);
    }

    [Theory]
    [InlineData("kind: connector", "kind: connector\n    extra: 1", "extra", Codes.UnknownKey)]
    [InlineData("Ping: {}", "Ping: { timeout: 5 }", "timeout", Codes.UnknownKey)]
    [InlineData("country: string", "country: ''", "''", Codes.SchemaOther)]
    [InlineData("country: string", "country: [string]", "[string]", Codes.WrongType)]
    public void Invalid_shapes_have_positioned_schema_errors(string from, string to, string at, string code)
    {
        Assert.Contains(from, Ports);
        var yaml = Ports.Replace(from, to);
        var all = Check(yaml);
        var d = Assert.Single(all);
        Assert.Equal("customers.app.yaml", d.File);
        Assert.Equal(code, d.Code);
        Assert.Equal(At(yaml, at), (d.Line, d.Col));
    }

    [Fact]
    public void Misspelt_top_level_key_lists_ports_among_the_allowed_keys()
    {
        var d = Assert.Single(Check(Ports.Replace("ports:", "port:")));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal((1, 1), (d.Line, d.Col));
        Assert.Contains("unknown key 'port'", d.Message);
        Assert.Contains("Did you mean 'ports'?", d.Message);
    }

    [Theory]
    [InlineData("uses: [TaxRegistry, Orders.Shipping]", "uses: [taxRegistry]", "taxRegistry")]
    [InlineData("uses: [TaxRegistry, Orders.Shipping]", "uses: [Orders.Sub.Shipping]", "Orders.Sub")]
    [InlineData("uses: [TaxRegistry, Orders.Shipping]", "uses: [Tax-Registry]", "Tax-Registry")]
    public void A_uses_item_with_a_bad_pattern(string from, string to, string at)
    {
        Assert.Contains(from, Ports);
        var yaml = Ports.Replace(from, to);
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.BadPattern, d.Code);
        Assert.Equal(At(yaml, at), (d.Line, d.Col));
        Assert.Contains("does not match the required pattern", d.Message);
    }

    [Fact]
    public void An_empty_uses_list_is_refused()
    {
        var yaml = Ports.Replace("uses: [TaxRegistry, Orders.Shipping]", "uses: []");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.OutOfRange, d.Code);
        Assert.Contains("must not be empty", d.Message);
    }

    [Fact]
    public void Uses_as_a_single_name_is_refused()
    {
        var d = Assert.Single(Check(Ports.Replace("uses: [TaxRegistry, Orders.Shipping]", "uses: TaxRegistry")));
        Assert.Equal(Codes.WrongType, d.Code);
        Assert.Contains("must be a list", d.Message);
    }

    [Fact]
    public void Uses_stays_unknown_on_a_command()
    {
        const string yaml = "commands:\n  Verify:\n    on: Customer\n    uses: [TaxRegistry]\n";
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Contains("unknown key 'uses'", d.Message);
    }
}
