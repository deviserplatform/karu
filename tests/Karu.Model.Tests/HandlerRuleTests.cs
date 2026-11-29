using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>add-handlers-and-events group 4 (tasks 4.1, 4.2): contract shapes of the new kinds (KARU901), a command's
/// <c>handler</c> (KARU921), KARU807 counting <c>handler</c>, and contract kinds named where a calculation or rule is
/// expected. Each hnd-* fixture's expected.txt pins the exact set of diagnostics; these tests pin code, location and
/// message.</summary>
public class HandlerRuleTests
{
    const string App = ExtFixture.App;

    /// <summary>The fixture's one diagnostic with <paramref name="code"/>; other diagnostics are pinned by expected.txt.</summary>
    internal static Diagnostic One(string fixture, string code) =>
        Assert.Single(ExtFixture.Load(fixture), d => d.Code == code);

    // ---- 4.1 contract shapes ----

    [Fact]
    public void Handler_with_an_output() =>
        ExtFixture.Single("hnd-handler-output", App, 14, 62, Codes.ContractShape,
            "contract 'ApplyPriceChange' is a command handler; a command handler has no output");

    [Fact]
    public void Calculation_without_input_is_reported_at_the_name() =>
        ExtFixture.Single("hnd-calc-without-input", App, 16, 3, Codes.ContractShape,
            "contract 'IsPremium' is a calculation and declares no input; add input: <Entity>");

    [Fact]
    public void Event_on_a_rule() =>
        ExtFixture.Single("hnd-rule-with-event", App, 15, 52, Codes.ContractShape,
            "contract 'ProductIsComplete' is a rule; only event handlers declare event");

    [Fact]
    public void Rules_list_naming_a_command_handler() =>
        ExtFixture.Single("hnd-rules-names-handler", App, 12, 13, Codes.RuleTarget,
            "'ApplyPriceChange' is a command handler; rules names rules only");

    [Fact]
    public void Computed_by_an_event_handler() =>
        ExtFixture.Single("hnd-computed-by-handler", App, 7, 40, Codes.ComputedTarget,
            "field 'premium' is computed by 'RecordPriceChange', which is an event handler; computed names a calculation");

    // ---- 4.2 handler on commands ----

    [Fact]
    public void Handler_names_a_rule() =>
        ExtFixture.Single("hnd-names-rule", App, 21, 14, Codes.HandlerTarget,
            "'PremiumNeedsWarranty' is a rule; handler names a command handler");

    [Fact]
    public void Handler_on_another_entity() =>
        ExtFixture.Single("hnd-other-entity", App, 28, 14, Codes.HandlerTarget,
            "command handler 'ApplyPriceChange' has input 'Catalogue.Product', not 'Catalogue.Brand'");

    [Fact]
    public void Misspelt_handler() =>
        ExtFixture.Is(One("hnd-misspelt", Codes.HandlerTarget), App, 21, 14, Codes.HandlerTarget,
            "'ApplyPriceChang' is not a contract of feature 'catalogue'; did you mean 'ApplyPriceChange'?");

    [Fact]
    public void Unknown_handler_without_suggestion_lists_the_command_handlers() =>
        ExtFixture.Is(One("hnd-no-suggestion", Codes.HandlerTarget), App, 21, 14, Codes.HandlerTarget,
            "'Reprice' is not a contract of feature 'catalogue'. Command handlers: ApplyPriceChange");

    [Fact]
    public void Handler_in_an_unknown_feature() =>
        ExtFixture.Is(One("hnd-unknown-feature", Codes.HandlerTarget), App, 21, 14, Codes.HandlerTarget,
            "'Orders.ApplyPriceChange' is not a contract: there is no feature 'Orders'");

    [Fact]
    public void A_misspelt_handler_leaves_its_contract_unused() =>
        ExtFixture.Is(One("hnd-misspelt", Codes.UnusedContract), App, 14, 3, Codes.UnusedContract,
            "contract 'ApplyPriceChange' is not used by any computed field, rules list, command handler or subscriber", Severity.Warning);

    [Fact]
    public void Command_that_does_nothing() =>
        ExtFixture.Single("hnd-emits-only", App, 23, 3, Codes.CommandShape,
            "command 'Touch' does nothing: a command declares 'transition', 'sets', 'handler', 'collection' or 'kind'");

    [Fact]
    public void Receive_stock_handler_only_command_loads()
    {
        Assert.Empty(ExtFixture.Load("hnd-receive-stock"));
        var model = ExtFixture.Build("hnd-receive-stock");
        var command = model.FindCommand("inventory", "ReceiveStock")!;
        Assert.Equal((CommandKind.Custom, "Inventory.ApplyStockMovement", (TransitionDef?)null, 0),
            (command.Kind, command.Handler, command.Transition, command.Sets.Count));
        Assert.Equal(["quantity"], command.Input.Select(f => f.Name));
        Assert.Empty(command.Emits);
    }
}
