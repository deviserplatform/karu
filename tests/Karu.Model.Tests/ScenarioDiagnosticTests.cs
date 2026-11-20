using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

public class ScenarioDiagnosticTests
{
    const string Create = "{ create: { entity: Product, set: {} }, as: { user: manager.dev } }";
    const string Decide = "{ approve: { record: P-1, step: ManagerReview }, as: { user: manager.dev } }";

    [Theory]
    [InlineData("{ rejected: true }", "requires errors")]
    [InlineData("{ errors: [{ field: sku }] }", "requires rejected: true")]
    [InlineData("{ rejected: true, forbidden: true, errors: [{ field: sku }] }", "mutually exclusive")]
    [InlineData("{ rejected: true, errors: [{ rule: IsPremium }] }", "not an applicable rule")]
    [InlineData("{ rejected: true, errors: [{ rule: readonlyWhen }] }", "rule 'readonlyWhen' was not found")]
    [InlineData("{ rejected: true, errors: [{ rule: Customers.AddressRule }] }", "not an applicable rule")]
    [InlineData("{ rejected: true, errors: [{ field: skuu }] }", "has no field 'skuu'")]
    [InlineData("{ Notification: [{ to: managr.dev, message: Hi }] }", "not a devIdentity user")]
    [InlineData("{ Notification: [{ to: { role: Manager }, message: Hi }] }", "not used as a step role")]
    [InlineData("{ Notification: [{ to: { role: System }, message: Hi }] }", "not a declared ordinary role")]
    [InlineData("{ Approval: [{ record: P-1, step: ManagrReview, state: Requested }] }", "approval step 'ManagrReview'")]
    [InlineData("{ Approval: [{ record: P-1, step: ManagerReview, state: Active }] }", "approval state 'Active'")]
    public void Refusal_and_platform_names_are_checked(string expect, string message)
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Create, expect));
        var diagnostic = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal(Codes.ScenarioReference, diagnostic.Code);
        Assert.Contains(message, diagnostic.Message);
        Assert.Equal(5, diagnostic.Line);
    }

    [Theory]
    [InlineData("{ rejected: true, errors: [{ rule: PremiumNeedsWarranty }] }")]
    [InlineData("{ rejected: true, errors: [{ rule: notAvailable }] }")]
    [InlineData("{ rejected: true, errors: [{ rule: referenced }] }")]
    [InlineData("{ Approval: [{ record: P-1, step: ManagerReview, state: Requested }, { record: P-1, step: FinanceReview, state: Waiting }] }")]
    [InlineData("{ Approval: [{ record: P-1, step: FinanceReview, state: Rejected }] }")]
    public void Applicable_rules_reserved_refusals_and_public_states_are_valid(string expect)
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Create, expect));
        Assert.Empty(fixture.Load().Diagnostics);
    }

    [Fact]
    public void Approval_action_step_is_contextual_and_synthetic_recipient_must_be_a_used_role()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Decide.Replace("ManagerReview", "ManagrReview")));
        var error = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal(Codes.ScenarioReference, error.Code);
        Assert.Equal(4, error.Line);
        Assert.Contains("did you mean 'ManagerReview'", error.Message);
        fixture.Set(ScenarioNameTests.Case(Create.Replace("user: manager.dev", "role: Manager"),
            "{ Notification: [{ to: { role: Manager }, message: Hi }] }"));
        Assert.Empty(fixture.Load().Diagnostics);
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00")]
    [InlineData("2026-02-30T00:00:00Z")]
    [InlineData("yesterday")]
    [InlineData("2026-01-01")]
    public void Now_requires_a_real_iso_instant_with_an_explicit_timezone(string now)
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Create) + $"    now: '{now}'\n");
        var diagnostic = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal(Codes.ScenarioReference, diagnostic.Code);
        Assert.Contains("now", diagnostic.Message);
        Assert.Equal(6, diagnostic.Line);
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00Z")]
    [InlineData("2026-01-01T09:00:00.1234567+02:00")]
    [InlineData("2026-01-01T00:00-05:00")]
    public void Now_accepts_existing_iso_timestamp_forms(string now)
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Create) + $"    now: '{now}'\n");
        Assert.Empty(fixture.Load().Diagnostics);
    }

    [Fact]
    public void Duplicate_case_names_are_reported_at_the_second_name()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        var first = ScenarioNameTests.Case(Create);
        fixture.Set(first + first["scenarios:\n".Length..]);
        var diagnostic = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal(Codes.ScenarioReference, diagnostic.Code);
        Assert.Contains("duplicate scenario name", diagnostic.Message);
        Assert.Equal(6, diagnostic.Line);
    }

    [Theory]
    [InlineData("quantity", "'12'")]
    [InlineData("quantity", "2147483648")]
    [InlineData("flag", "yes")]
    [InlineData("day", "'2026-02-30'")]
    [InlineData("stamp", "'not a time'")]
    [InlineData("status", "Drfat")]
    [InlineData("sku", "12")]
    [InlineData("price", "'1.001'")]
    [InlineData("price", "'10000000000.00'")]
    [InlineData("brand", "{ name: Brand }")]
    public void Given_literals_must_fit_storage_types_and_enums(string field, string value)
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Create, given: $"{{ Product: [{{ {field}: {value} }}] }}"));
        var diagnostic = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal(Codes.ScenarioReference, diagnostic.Code);
        Assert.Equal(3, diagnostic.Line);
        Assert.Contains(field, diagnostic.Message);
    }

    [Fact]
    public void Given_accepts_yaml12_text_quoted_decimals_dates_offsets_and_nullable_values()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Create, given:
            "{ Product: [{ sku: on, name: yes, price: '9.990', quantity: 12, flag: true, day: '2026-02-28', stamp: '2026-01-01T09:00:00+02:00', status: Draft, premium: null, brand: FutureBrand }] }"));
        Assert.Empty(fixture.Load().Diagnostics);
    }

    [Fact]
    public void Broken_declarations_and_schema_do_not_cascade_into_scenario_diagnostics()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case("{ command: PublshProduct, on: P, as: { role: Missing } }"));
        File.AppendAllText(Path.Combine(fixture.Root, "features", "catalogue", "catalogue.app.yaml"), "unknown: true\n");
        var diagnostics = fixture.Load().Diagnostics;
        Assert.Contains(diagnostics, d => d.Code == Codes.UnknownKey);
        Assert.DoesNotContain(diagnostics, d => d.Code == Codes.ScenarioReference);
    }

    [Fact]
    public void Error_paths_validate_value_parts_and_indexed_child_names()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(
            "{ update: C-1, entity: Customers.Customer, set: {}, as: { role: Manager } }",
            "{ rejected: true, errors: [{ field: billing.city }, { field: 'addresses[0].address.postalCode' }, { rule: Customers.AddressRule }] }"));
        Assert.Empty(fixture.Load().Diagnostics);
        fixture.Set(ScenarioNameTests.Case(
            "{ update: C-1, entity: Customers.Customer, set: {}, as: { role: Manager } }",
            "{ rejected: true, errors: [{ field: 'addresses[0].address.pstalCode' }] }"));
        var error = Assert.Single(fixture.Load().Diagnostics);
        Assert.Contains("has no field 'pstalCode'", error.Message);
        Assert.Equal(5, error.Line);
    }

    [Fact]
    public void A_value_part_cannot_jump_back_to_its_root_collection()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(
            "{ update: C-1, entity: Customers.Customer, set: {}, as: { role: Manager } }",
            "{ rejected: true, errors: [{ field: 'billing.addresses[0].label' }] }"));
        var error = Assert.Single(fixture.Load().Diagnostics);
        Assert.Contains("value object 'Address' has no field 'addresses'", error.Message);
    }

    [Fact]
    public void Cross_feature_command_inputs_resolve_references_in_the_command_feature()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        var path = Path.Combine(fixture.Root, "features", "catalogue", "catalogue.app.yaml");
        var text = File.ReadAllText(path).Replace("commands:\n", "commands:\n  CrossChange:\n    on: Customers.Customer\n    input: { code: { type: string }, brand: { ref: Brand } }\n    sets: { number: $input.code }\n");
        text += "  CrossChange: [Manager]\n";
        File.WriteAllText(path, text);
        fixture.Set(ScenarioNameTests.Case("{ command: CrossChange, on: C-1, as: { role: Manager } }",
            "{ rejected: true, errors: [{ field: brand.name }] }"));
        Assert.Empty(fixture.Load().Diagnostics);
    }

    [Fact]
    public void Decision_comment_is_a_field_in_the_approval_action_context()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Decide, "{ rejected: true, errors: [{ field: comment }] }"));
        Assert.Empty(fixture.Load().Diagnostics);
    }

    [Theory]
    [InlineData("{ create: { entity: Product, set: { skuu: P-1 } }, as: { user: manager.dev } }", "{ Product: [] }", "/scenarios/0/when/create/set/skuu", true)]
    [InlineData("{ delete: P-1, entity: Product, as: { user: managr.dev } }", "{ Product: [] }", "/scenarios/0/when/as/user", false)]
    [InlineData("{ delete: P-1, entity: Product, as: { role: Managr } }", "{ Product: [] }", "/scenarios/0/when/as/role", false)]
    [InlineData(Create, "{ Approval: [{ record: P-1, step: ManagerReview, state: Active }] }", "/scenarios/0/expect/Approval/0/state", false)]
    public void Contextual_errors_point_to_the_exact_source_key_or_value(string action, string expect, string pointer, bool key)
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(action, expect));
        var loaded = fixture.Load();
        var node = loaded.Features[0].Scenarios!.PointerToNode(pointer, key)!;
        var diagnostic = Assert.Single(loaded.Diagnostics);
        Assert.Equal(Codes.ScenarioReference, diagnostic.Code);
        Assert.Equal((node.File, node.Line, node.Col), (diagnostic.File, diagnostic.Line, diagnostic.Col));
    }

    [Fact]
    public void Two_way_scenario_references_do_not_create_application_dependency_cycles()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        fixture.Set(ScenarioNameTests.Case(Create, given: "{ Customers.Customer: [{ number: C-1 }] }"));
        fixture.Set(ScenarioNameTests.Case("{ delete: P-1, entity: Catalogue.Product, as: { role: Manager } }",
            "{ Catalogue.Product: [] }"), "customers");
        var built = MetamodelBuilder.Build(fixture.Load());
        Assert.Empty(built.Diagnostics);
        Assert.NotNull(built.Model);
    }

    [Fact]
    public void Missing_required_child_values_are_valid_action_data_not_empty_expectations()
    {
        using var fixture = new ScenarioNameTests.Fixture();
        var app = Path.Combine(fixture.Root, "features", "customers", "customers.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("label: { type: string }", "label: { type: string, required: true }"));
        fixture.Set(ScenarioNameTests.Case(
            "{ create: { entity: Customers.Customer, set: { addresses: [{}] } }, as: { role: Manager } }",
            "{ rejected: true, errors: [{ field: 'addresses[0].label' }] }"));
        Assert.Empty(fixture.Load().Diagnostics);
        fixture.Set(ScenarioNameTests.Case(Create, "{ Customers.Customer: [{ addresses: [{}] }] }"));
        var error = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal(Codes.ScenarioReference, error.Code);
        Assert.Contains("needs nonempty row maps", error.Message);
    }

    [Theory]
    [InlineData("reject", "reason")]
    [InlineData("approve", "note")]
    public void Approval_refusal_fields_include_the_selected_completion_command_inputs(string action, string field)
    {
        using var fixture = new ApprovalFixture();
        fixture.Edit("title: { type: string }", "title: { type: string, unique: true }")
            .Edit("note: { type: string }", "note: { type: string, required: true }")
            .Edit("onApproved: Publish", "onApproved: { command: Publish, input: { note: $comment } }");
        fixture.Write("features/catalogue/catalogue.scenarios.yaml", ScenarioNameTests.Case(
            "[{ create: { entity: Product, set: { title: P-1 } }, as: { user: manager.dev } }, " +
            $"{{ {action}: {{ record: P-1, step: Review }}, as: {{ user: manager.dev }} }}]",
            $"{{ rejected: true, errors: [{{ field: {field} }}] }}"));
        Assert.Empty(fixture.Load().Diagnostics);
    }

    [Fact]
    public void Approval_refusal_does_not_borrow_inputs_from_the_other_decision()
    {
        using var fixture = new ApprovalFixture();
        fixture.Write("features/catalogue/catalogue.scenarios.yaml", ScenarioNameTests.Case(
            "{ approve: { record: P-1, step: Review }, as: { user: manager.dev } }",
            "{ rejected: true, errors: [{ field: reason }] }"));
        var error = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal(Codes.ScenarioReference, error.Code);
        Assert.Contains("has no field 'reason'", error.Message);
    }
}
