namespace Karu.Runtime.Tests;

/// <summary>Group 8 on PostgreSQL: the same <see cref="FieldConditionApiCases"/> as <see cref="FieldConditionApiTests"/>,
/// over a fresh schema (field-conditions "Field conditions on every provider").</summary>
public sealed class PostgresFieldConditionApiTests
{
    [PostgresFact] public Task Business_customer_without_a_tax_number() => FieldConditionApiCases.BusinessWithoutTaxNumber(true);
    [PostgresFact] public Task Consumer_without_a_tax_number() => FieldConditionApiCases.ConsumerWithoutTaxNumber(true);
    [PostgresFact] public Task Switching_to_Business_on_update() => FieldConditionApiCases.SwitchingToBusiness(true);
    [PostgresFact] public Task Required_errors_follow_field_errors_and_precede_rule_errors() => FieldConditionApiCases.OrderingAmongErrors(true);
    [PostgresFact] public Task Value_field_with_requiredWhen_and_a_part_path() => FieldConditionApiCases.ValueFieldRequiredWhen(true);
    [PostgresFact] public Task Entity_without_the_keyword_is_unchanged() => FieldConditionApiCases.EntityWithoutTheKeyword(true);
    [PostgresFact] public Task Transition_makes_a_field_required() => FieldConditionApiCases.TransitionMakesAFieldRequired(true);
    [PostgresFact] public Task Sets_that_empties_the_field() => FieldConditionApiCases.SetsThatEmptiesTheField(true);
    [PostgresFact] public Task Handler_that_empties_the_field() => FieldConditionApiCases.HandlerThatEmptiesTheField(true);
    [PostgresFact] public Task Explicit_update_handler_that_empties_the_field() => FieldConditionApiCases.ExplicitUpdateHandler(true);
    [PostgresFact] public Task Active_product_price_refused() => FieldConditionApiCases.ActiveProductPriceRefused(true);
    [PostgresFact] public Task Price_left_out_keeps_its_value() => FieldConditionApiCases.PriceLeftOutKeepsItsValue(true);
    [PostgresFact] public Task Draft_product_price_changes() => FieldConditionApiCases.DraftProductPriceChanges(true);
    [PostgresFact] public Task Refusal_409_wins_over_422() => FieldConditionApiCases.Refusal409WinsOver422(true);
    [PostgresFact] public Task Value_field_read_only_by_part() => FieldConditionApiCases.ValueFieldReadOnlyByPart(true);
    [PostgresFact] public Task Commands_create_and_delete_ignore_the_field_condition() => FieldConditionApiCases.CommandsCreateAndDeleteAreUnaffected(true);
    [PostgresFact] public Task Read_only_names_on_the_record() => FieldConditionApiCases.ReadOnlyNamesOnTheRecord(true);

    [PostgresFact]
    public async Task Responses_and_stored_rows_equal_those_of_sqlite()
    {
        var sqlite = await FieldConditionApiCases.Transcript(false);
        var postgres = await FieldConditionApiCases.Transcript(true);
        FieldConditionApiCases.AssertTranscriptShape(postgres);
        Assert.Equal(sqlite, postgres);
    }
}
