using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The aggregate keywords of the application schema (add-children-and-value-objects design D2): children as a
/// string or as the long form, without oneOf, with both error messages pinned.</summary>
public class AggregateSchemaTests
{
    const string Valid = """
        entities:
          Customer:
            aggregate: true
            fields:
              status: { type: enum, values: [Active, Blocked] }
            children:
              addresses: { entity: CustomerAddress, readonlyWhen: { status: Blocked } }
              contacts: CustomerContact
              notes: { entity: Customers.CustomerNote }
          CustomerAddress: { fields: { label: { type: string } } }
          CustomerContact: { fields: { name: { type: string } } }
          CustomerNote: { fields: { text: { type: string } } }
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml) => ValueObjectSchemaTests.Check(yaml);

    [Fact]
    public void Children_as_a_name_and_as_the_long_form_load() => Assert.Empty(Check(Valid));

    [Fact]
    public void A_misspelt_key_in_the_long_form_is_a_positioned_error()
    {
        var errors = Check(Valid.Replace("{ entity: CustomerAddress,", "{ entiy: CustomerAddress,"));
        Assert.Equal(2, errors.Count);
        var unknown = Assert.Single(errors, d => d.Code == Codes.UnknownKey);
        Assert.Equal((7, 20), (unknown.Line, unknown.Col));
        Assert.Equal("unknown key 'entiy' in collection 'addresses' of entity 'Customer'. Did you mean 'entity'? Allowed keys: entity, key, readonlyWhen",
            unknown.Message);
        var missing = Assert.Single(errors, d => d.Code == Codes.MissingRequired);
        Assert.Equal((7, 7), (missing.Line, missing.Col));
        Assert.Equal("missing required key 'entity' in collection 'addresses' of entity 'Customer'", missing.Message);
    }

    [Fact]
    public void A_number_as_a_collection_is_a_positioned_type_error()
    {
        var d = Assert.Single(Check(Valid.Replace("contacts: CustomerContact", "contacts: 42")));
        Assert.Equal(Codes.WrongType, d.Code);
        Assert.Equal((8, 17), (d.Line, d.Col));
        Assert.Equal("collection 'contacts' of entity 'Customer' must be a child entity name, or { entity: <Entity>, readonlyWhen: <condition> }, but is 42",
            d.Message);
    }

    [Theory]
    [InlineData("contacts: CustomerContact", "contacts: customerContact")]
    [InlineData("contacts: CustomerContact", "contacts: { readonlyWhen: { status: Blocked } }")]
    [InlineData("aggregate: true", "aggregate: yes please")]
    [InlineData("readonlyWhen: { status: Blocked }", "readonlyWhen: Blocked")]
    public void Invalid_shapes_have_positioned_schema_errors(string from, string to)
    {
        Assert.Contains(from, Valid);
        var errors = Check(Valid.Replace(from, to));
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.True(d.Line > 0); Assert.True(d.Col > 0); });
    }

    [Fact]
    public void An_empty_children_block_is_an_error() =>
        Assert.Contains(Check("entities: { Customer: { aggregate: true, fields: { name: { type: string } }, children: {} } }"),
            d => d.Code == Codes.OutOfRange);
}
