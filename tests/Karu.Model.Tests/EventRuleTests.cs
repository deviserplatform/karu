using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>add-handlers-and-events group 4 (tasks 4.1, 4.3, 4.4): event names (KARU305, KARU505), a contract's
/// <c>event</c> (KARU922), <c>emits</c> (KARU923), payloads (KARU924), subscribers (KARU925, KARU926), unemitted events
/// (KARU927) and unused event handlers (KARU908). Each evt-* fixture's expected.txt pins the exact set of diagnostics;
/// these tests pin code, location and message.</summary>
public class EventRuleTests
{
    const string App = ExtFixture.App;

    static Diagnostic One(string fixture, string code) => HandlerRuleTests.One(fixture, code);

    [Fact]
    public void Valid_events_fixture_loads_with_no_diagnostic() => Assert.Empty(ExtFixture.Load("evt-valid"));

    // ---- 4.1 contracts ----

    [Fact]
    public void Event_handler_with_an_input() =>
        ExtFixture.Single("evt-handler-input", App, 15, 68, Codes.ContractShape,
            "contract 'RecordPriceChange' is an event handler, which receives its event, not a record; remove input");

    [Fact]
    public void Unknown_event_of_a_contract_has_a_did_you_mean() =>
        ExtFixture.Single("evt-contract-event-unknown", App, 15, 51, Codes.ContractEvent,
            "contract 'RecordPriceChange' handles 'ProductRepricd', which is not an event of feature 'catalogue'; did you mean 'ProductRepriced'?");

    [Fact]
    public void Contract_event_in_an_unknown_feature() =>
        ExtFixture.Single("evt-contract-event-no-feature", App, 15, 51, Codes.ContractEvent,
            "contract 'RecordPriceChange' handles 'Orders.OrderShipped', but there is no feature 'Orders'");

    // ---- 4.3 events and emits ----

    [Fact]
    public void Event_named_like_a_command() =>
        ExtFixture.Single("evt-named-like-command", App, 26, 3, Codes.DuplicateElementName,
            "'RepriceProduct' is already a command in this feature; entities, queries, commands, contracts, pages and events of a feature need unique names, so rename the event");

    [Fact]
    public void Event_name_must_be_pascal_case_and_gets_no_unemitted_warning_on_top() =>
        ExtFixture.Single("evt-casing", App, 26, 3, Codes.NameCasing, "event name 'productArchived' must be PascalCase, e.g. ProductArchived");

    [Fact]
    public void Page_named_like_an_event() =>
        ExtFixture.Single("evt-page-named-like-event", ExtFixture.Ui, 2, 3, Codes.DuplicateElementName,
            "'ProductRepriced' is already an event in this feature; pages, entities, queries, commands, contracts and events of a feature need unique names, so rename the page");

    [Fact]
    public void Event_field_named_id() =>
        ExtFixture.Single("evt-field-id", App, 25, 79, Codes.ReservedFieldId,
            "the platform provides the id field; remove 'id' from the declared fields");

    [Fact]
    public void Misspelt_event()
    {
        ExtFixture.Is(One("evt-misspelt", Codes.EmitsTarget), App, 22, 12, Codes.EmitsTarget,
            "'ProductRepricd' is not an event of feature 'catalogue'; did you mean 'ProductRepriced'?");
        ExtFixture.Is(One("evt-misspelt", Codes.UnemittedEvent), App, 25, 3, Codes.UnemittedEvent,
            "event 'ProductRepriced' is not emitted by any command", Severity.Warning);
    }

    [Fact]
    public void Event_of_another_feature() =>
        ExtFixture.Single("evt-other-feature", App, 22, 30, Codes.EmitsTarget,
            "command 'RepriceProduct' emits 'Orders.OrderShipped'; a command emits events of its own feature 'catalogue'");

    [Fact]
    public void Event_listed_twice_also_when_qualified() =>
        ExtFixture.Single("evt-listed-twice", App, 22, 30, Codes.EmitsTarget, "event 'Catalogue.ProductRepriced' is listed twice");

    [Fact]
    public void Field_from_neither_input_nor_record() =>
        ExtFixture.Single("evt-payload-unknown", App, 22, 12, Codes.EventPayload,
            "event 'ProductRepriced' field 'reason' is neither an input of 'RepriceProduct' nor a field of 'Product'");

    [Fact]
    public void Type_differs() =>
        ExtFixture.Single("evt-payload-type", App, 22, 12, Codes.EventPayload,
            "event 'ProductRepriced' field 'price' is int, but 'Product.price' is decimal");

    [Fact]
    public void Input_type_differs() =>
        ExtFixture.Single("evt-payload-input-type", App, 22, 12, Codes.EventPayload,
            "event 'ProductRepriced' field 'percent' is int, but input 'percent' of 'RepriceProduct' is decimal");

    [Fact]
    public void Status_as_text() => Assert.Empty(ExtFixture.Load("evt-payload-enum"));

    [Fact]
    public void A_stored_computed_field_fills_an_event_field() => Assert.Empty(ExtFixture.Load("evt-payload-stored"));

    [Fact]
    public void Reference_field_cannot_fill_an_event_field() =>
        ExtFixture.Single("evt-payload-ref", App, 26, 12, Codes.EventPayload,
            "event 'ProductRepriced' field 'brand' cannot be filled from 'Product.brand', a reference; event fields are string, int, decimal, bool, date or datetime");

    [Fact]
    public void Field_calculated_on_read_cannot_fill_an_event_field() =>
        ExtFixture.Single("evt-payload-not-stored", App, 24, 12, Codes.EventPayload,
            "event 'ProductRepriced' field 'label' cannot be filled from 'Product.label', which is calculated on read and not stored");

    [Fact]
    public void Declared_but_never_emitted()
    {
        ExtFixture.Single("evt-unemitted", App, 26, 3, Codes.UnemittedEvent, "event 'ProductArchived' is not emitted by any command", Severity.Warning);
        Assert.NotNull(ExtFixture.Build("evt-unemitted").FindEvent("Catalogue.ProductArchived"));
    }

    // ---- 4.4 subscribers ----

    [Fact]
    public void Subscriber_in_another_feature() => Assert.Empty(ExtFixture.Load("evt-two-features"));

    [Fact]
    public void Handler_for_another_event() =>
        ExtFixture.Single("evt-subscriber-other-event", App, 36, 37, Codes.SubscriberEvent,
            "'RecordDiscontinuation' handles 'Catalogue.ProductDiscontinued', not 'Catalogue.ProductRepriced'");

    [Fact]
    public void Unknown_event() =>
        ExtFixture.Single("evt-subscriber-unknown-event", App, 28, 11, Codes.SubscriberTarget,
            "'ProductRepricd' is not an event of feature 'catalogue'; did you mean 'ProductRepriced'?");

    [Fact]
    public void Subscriber_event_in_an_unknown_feature() =>
        ExtFixture.Single("evt-subscriber-no-feature", App, 28, 11, Codes.SubscriberTarget,
            "'Orders.ProductRepriced' is not an event: there is no feature 'Orders'");

    [Fact]
    public void Handler_subscribed_twice() =>
        ExtFixture.Single("evt-subscribed-twice", App, 29, 47, Codes.SubscriberEvent, "'RecordPriceChange' is subscribed twice");

    [Fact]
    public void Handler_of_another_feature() =>
        ExtFixture.Single("evt-subscriber-handler-other-feature", App, 29, 37, Codes.SubscriberTarget,
            "a subscriber's handler is a contract of its own feature 'catalogue'; 'Orders.NoteReprice' is not");

    [Fact]
    public void Subscriber_handler_that_is_a_command_handler() =>
        ExtFixture.Is(One("evt-subscriber-not-handler", Codes.SubscriberTarget), App, 28, 37, Codes.SubscriberTarget,
            "'ApplyPriceChange' is a command handler; a subscriber's handler is an event handler");

    [Fact]
    public void Misspelt_subscriber_handler() =>
        ExtFixture.Is(One("evt-subscriber-misspelt-handler", Codes.SubscriberTarget), App, 28, 37, Codes.SubscriberTarget,
            "'RecordPriceChang' is not a contract of feature 'catalogue'; did you mean 'RecordPriceChange'?");

    [Fact]
    public void Event_handler_without_subscriber()
    {
        ExtFixture.Single("evt-handler-without-subscriber", App, 15, 3, Codes.UnusedContract,
            "contract 'RecordPriceChange' is not used by any computed field, rules list, command handler or subscriber", Severity.Warning);
        Assert.NotNull(ExtFixture.Build("evt-handler-without-subscriber").FindContract("Catalogue.RecordPriceChange"));
    }
}
