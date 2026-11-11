using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>requiredWhen and readonlyWhen on fields in the application schema (add-conditions-audit-row-filter D2).</summary>
public class FieldConditionSchemaTests
{
    const string Template = """
        entities:
          Product:
            fields:
              name:   { type: string }
              brand:  { type: int }
              status: { type: enum, values: [Draft, Active] }
              note:   { type: string, CONDITION }
        """;

    static IReadOnlyList<Diagnostic> Check(string field) =>
        ValueObjectSchemaTests.Check(Template.Replace("CONDITION", field));

    [Theory]
    [InlineData("requiredWhen: { status: Active }")]
    [InlineData("requiredWhen: { status: [Draft, Active] }")]
    [InlineData("requiredWhen: { field: status, op: ne, value: Draft }")]
    [InlineData("requiredWhen: { field: name, op: isNull }")]
    [InlineData("requiredWhen: { field: status, op: in, value: [Draft, Active] }")]
    [InlineData("requiredWhen: { all: [{ status: Active }, { name: x }] }")]
    [InlineData("requiredWhen: { any: [{ status: Active }, { name: x }] }")]
    [InlineData("requiredWhen: { not: { status: Active } }")]
    [InlineData("readonlyWhen: { status: Active }")]
    [InlineData("readonlyWhen: { field: name, op: contains, value: x }")]
    [InlineData("readonlyWhen: { all: [{ status: Active }, { not: { field: name, op: isNull } }] }")]
    [InlineData("requiredWhen: { status: Active }, readonlyWhen: { status: Draft }")]
    public void Every_condition_form_is_accepted(string field) => Assert.Empty(Check(field));

    [Theory]
    [InlineData("requiredWhen", "{ field: status, op: eq, valeu: Active }")]
    [InlineData("readonlyWhen", "{ field: status, opp: eq, value: Active }")]
    [InlineData("requiredWhen", "{ all: [{ field: status, op: eq, valeu: Active }] }")]
    public void A_misspelt_key_inside_a_field_condition_is_a_positioned_schema_error(string keyword, string condition)
    {
        var errors = Check($"{keyword}: {condition}");
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.True(d.Line > 0, d.ToString()); Assert.True(d.Col > 0, d.ToString()); Assert.Equal(Severity.Error, d.Severity); });
    }

    [Fact]
    public void A_misspelt_keyword_lists_the_new_keywords_among_the_allowed_ones()
    {
        var d = Assert.Single(Check("requiredWen: { status: Active }"));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Contains("Did you mean 'requiredWhen'?", d.Message);
        Assert.Contains("requiredWhen, readonlyWhen", d.Message);
    }

    [Fact]
    public void A_scalar_is_not_a_condition() => Assert.NotEmpty(Check("requiredWhen: Active"));
}
