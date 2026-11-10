namespace Karu.Runtime.Tests;

/// <summary>Add-children-and-value-objects group 5 on PostgreSQL: the same <see cref="AggregateApiCases"/> as
/// <see cref="AggregateApiTests"/>, over a fresh schema (aggregates "Same results on every provider").</summary>
public sealed class PostgresAggregateApiTests
{
    [PostgresFact] public Task Read_a_root_with_its_children() => AggregateApiCases.ReadRootWithChildren(true);
    [PostgresFact] public Task Child_routes_answer_404_naming_the_root() => AggregateApiCases.DirectChildRoutes(true);
    [PostgresFact] public Task Child_routes_answer_404_before_permissions() => AggregateApiCases.DirectChildRoutesBeforePermissions(true);
    [PostgresFact] public Task Create_a_customer_with_addresses() => AggregateApiCases.CreateWithAddresses(true);
    [PostgresFact] public Task Create_refusals_return_every_error_and_store_nothing() => AggregateApiCases.CreateRefusals(true);
    [PostgresFact] public Task Create_child_unique_violation_and_references() => AggregateApiCases.CreateUniqueAndReferences(true);
    [PostgresFact] public Task Update_edits_adds_and_removes_children() => AggregateApiCases.UpdateEditAddRemove(true);
    [PostgresFact] public Task Update_refuses_foreign_duplicate_and_bad_ids() => AggregateApiCases.UpdateIdRefusals(true);
    [PostgresFact] public Task Update_child_unique_violation_rolls_the_root_back() => AggregateApiCases.UpdateUniqueRollsBack(true);
    [PostgresFact] public Task Child_rule_refuses_and_nothing_changes() => AggregateApiCases.ChildRuleRefuses(true);
    [PostgresFact] public Task Child_rule_on_a_value_field_refuses_country_XX() => AggregateApiCases.ChildRuleRefusesOnCustomerAddress(true);
    [PostgresFact] public Task Events_and_approval_hooks_fire_once_per_root_write() => AggregateApiCases.EventsAndHooksFireOncePerRootWrite(true);

    [PostgresFact]
    public async Task Responses_and_stored_rows_equal_those_of_sqlite()
    {
        var sqlite = await AggregateApiCases.Transcript(false);
        var postgres = await AggregateApiCases.Transcript(true);
        AggregateApiCases.AssertTranscriptShape(postgres);
        Assert.Equal(sqlite, postgres);
    }
}
