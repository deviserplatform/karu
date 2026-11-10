namespace Karu.Runtime.Tests;

/// <summary>Add-children-and-value-objects group 5 on SQLite: the shared <see cref="AggregateApiCases"/> over
/// fixtures/customers-aggregate (PostgresAggregateApiTests runs the same cases on PostgreSQL).</summary>
public sealed class AggregateApiTests
{
    [Fact] public Task Read_a_root_with_its_children() => AggregateApiCases.ReadRootWithChildren(false);
    [Fact] public Task Child_routes_answer_404_naming_the_root() => AggregateApiCases.DirectChildRoutes(false);
    [Fact] public Task Child_routes_answer_404_before_permissions() => AggregateApiCases.DirectChildRoutesBeforePermissions(false);
    [Fact] public Task Create_a_customer_with_addresses() => AggregateApiCases.CreateWithAddresses(false);
    [Fact] public Task Create_refusals_return_every_error_and_store_nothing() => AggregateApiCases.CreateRefusals(false);
    [Fact] public Task Create_child_unique_violation_and_references() => AggregateApiCases.CreateUniqueAndReferences(false);
    [Fact] public Task Update_edits_adds_and_removes_children() => AggregateApiCases.UpdateEditAddRemove(false);
    [Fact] public Task Update_refuses_foreign_duplicate_and_bad_ids() => AggregateApiCases.UpdateIdRefusals(false);
    [Fact] public Task Update_child_unique_violation_rolls_the_root_back() => AggregateApiCases.UpdateUniqueRollsBack(false);
    [Fact] public Task Child_rule_refuses_and_nothing_changes() => AggregateApiCases.ChildRuleRefuses(false);
    [Fact] public Task Child_rule_on_a_value_field_refuses_country_XX() => AggregateApiCases.ChildRuleRefusesOnCustomerAddress(false);
    [Fact] public Task Events_and_approval_hooks_fire_once_per_root_write() => AggregateApiCases.EventsAndHooksFireOncePerRootWrite(false);

    [Fact]
    public async Task Transcript_has_the_expected_shape_on_sqlite() => AggregateApiCases.AssertTranscriptShape(await AggregateApiCases.Transcript(false));
}
