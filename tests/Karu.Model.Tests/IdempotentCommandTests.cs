using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>add-idempotent-commands group 1 (design D1): <c>idempotent</c> names a required string input of a custom
/// command; anything else is KARU336 at <c>idempotent</c>.</summary>
public sealed class IdempotentCommandTests
{
    const string Sales = """
        entities:
          Cart:
            fields:
              note: string?
        commands:
          Checkout:
            on: Cart
            idempotent: requestKey
            input:
              requestKey: { type: string, max: 128, required: true }
              count: int?
            sets:
              note: $input.requestKey
        """;

    static List<Diagnostic> Errors(string sales) =>
        FieldTypeTests.WithModel(new Dictionary<string, string> { ["sales"] = sales },
            root => ModelLoader.Load(root).Diagnostics.Where(d => d.Severity == Severity.Error).ToList());

    static Diagnostic Single(string sales)
    {
        var d = Assert.Single(Errors(sales));
        Assert.Equal(Codes.IdempotentKey, d.Code);
        var line = sales.Split('\n').ToList().FindIndex(l => l.Contains("idempotent:", StringComparison.Ordinal)) + 1;
        Assert.Equal((line, 17), (d.Line, d.Col));
        return d;
    }

    [Fact]
    public void A_required_string_input_is_the_request_key()
    {
        Assert.Empty(Errors(Sales));
        var model = FieldTypeTests.WithModel(new Dictionary<string, string> { ["sales"] = Sales }, root => MetamodelBuilder.Build(root).Model!);
        Assert.Equal("requestKey", model.Commands.Single(c => c.Name == "Checkout").Idempotent);
    }

    [Fact]
    public void An_optional_key_is_KARU336() =>
        Assert.EndsWith("but 'requestKey' is optional; make it required (drop the '?' or add required: true)",
            Single(Sales.Replace("{ type: string, max: 128, required: true }", "string?")).Message);

    [Fact]
    public void A_key_that_is_no_string_is_KARU336() =>
        Assert.EndsWith("but 'count' is not a string input", Single(Sales.Replace("idempotent: requestKey", "idempotent: count")).Message);

    [Fact]
    public void A_missing_key_is_KARU336_with_a_suggestion() =>
        Assert.EndsWith("but the command has no input 'requestKy'; did you mean 'requestKey'?",
            Single(Sales.Replace("idempotent: requestKey", "idempotent: requestKy")).Message);

    [Fact]
    public void A_kind_command_cannot_be_idempotent()
    {
        var sales = """
            entities:
              Cart:
                fields:
                  note: string?
            commands:
              SaveCart:
                kind: update
                on: Cart
                idempotent: requestKey
            """;
        Assert.Contains("a standard command takes no input, so it cannot be idempotent", Single(sales).Message);
    }
}
