using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Command handlers, events and subscribers on code-built defs (add-handlers-and-events design D2).</summary>
public class HandlerEventMetamodelTests
{
    static FieldDef Field(string name, FieldType type) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name));

    static FieldDef Percent() =>
        new("percent", FieldType.Decimal, Naming.Column("percent"), Label.ForField("catalogue", "RepriceProduct", "percent"), required: true);

    static CommandDef Command(string name, string? handler = null, IReadOnlyList<string>? emits = null,
        CommandKind kind = CommandKind.Custom, IReadOnlyList<SetDef>? sets = null) =>
        new(name, "catalogue", "Catalogue.Product", kind, null, null, kind == CommandKind.Custom ? [Percent()] : [], sets ?? [], [],
            handler, emits);

    // ---- contracts ----

    [Fact]
    public void Command_handler_contract_has_an_input_and_no_event()
    {
        var c = new ContractDef("ApplyPriceChange", "catalogue", ContractKind.CommandHandler, "Catalogue.Product", null, []);
        Assert.Equal((ContractKind.CommandHandler, "Catalogue.Product", true, (string?)null, (FieldType?)null, "Catalogue.ApplyPriceChange"),
            (c.Kind, c.Input, c.HasInput, c.Event, c.Output, c.QualifiedName));
    }

    [Fact]
    public void A_command_handler_with_an_output_throws()
    {
        var e = Assert.Throws<ArgumentException>(() =>
            new ContractDef("ApplyPriceChange", "catalogue", ContractKind.CommandHandler, "Catalogue.Product", FieldType.Decimal, []));
        Assert.Contains("a command handler has no output", e.Message);
    }

    [Fact]
    public void A_command_handler_without_an_input_or_with_an_event_throws()
    {
        Assert.Throws<ArgumentException>(() => new ContractDef("ApplyPriceChange", "catalogue", ContractKind.CommandHandler, "", null, []));
        Assert.Throws<ArgumentException>(() => new ContractDef("ApplyPriceChange", "catalogue", ContractKind.CommandHandler,
            "Catalogue.Product", null, [], "Catalogue.ProductRepriced"));
    }

    [Fact]
    public void Event_handler_contract_has_an_event_and_an_empty_input()
    {
        var c = new ContractDef("RecordPriceChange", "catalogue", ContractKind.EventHandler, "", null, [], "Catalogue.ProductRepriced");
        Assert.Equal((ContractKind.EventHandler, "", false, "Catalogue.ProductRepriced"), (c.Kind, c.Input, c.HasInput, c.Event));
    }

    [Fact]
    public void An_event_handler_without_an_event_throws()
    {
        var e = Assert.Throws<ArgumentException>(() =>
            new ContractDef("RecordPriceChange", "catalogue", ContractKind.EventHandler, "", null, []));
        Assert.Contains("needs an event", e.Message);
        Assert.Throws<ArgumentException>(() =>
            new ContractDef("RecordPriceChange", "catalogue", ContractKind.EventHandler, "", null, [], "ProductRepriced"));
    }

    [Fact]
    public void An_event_handler_with_an_input_or_an_output_throws()
    {
        Assert.Throws<ArgumentException>(() => new ContractDef("RecordPriceChange", "catalogue", ContractKind.EventHandler,
            "Catalogue.Product", null, [], "Catalogue.ProductRepriced"));
        Assert.Throws<ArgumentException>(() => new ContractDef("RecordPriceChange", "catalogue", ContractKind.EventHandler,
            "", FieldType.Bool, [], "Catalogue.ProductRepriced"));
    }

    [Theory]
    [InlineData(ContractKind.Calculation)]
    [InlineData(ContractKind.Rule)]
    public void Only_event_handlers_declare_an_event(ContractKind kind)
    {
        var e = Assert.Throws<ArgumentException>(() => new ContractDef("Check", "catalogue", kind, "Catalogue.Product",
            kind == ContractKind.Calculation ? FieldType.Bool : null, [], "Catalogue.ProductRepriced"));
        Assert.Contains("only event handlers declare an event", e.Message);
    }

    [Fact]
    public void Calculations_and_rules_keep_their_input()
    {
        var rule = new ContractDef("Check", "catalogue", ContractKind.Rule, "Catalogue.Product", null, []);
        Assert.Equal((true, (string?)null), (rule.HasInput, rule.Event));
        Assert.Throws<ArgumentException>(() => new ContractDef("IsPremium", "catalogue", ContractKind.Calculation, "", FieldType.Bool, []));
    }

    // ---- commands ----

    [Fact]
    public void A_custom_command_with_only_a_handler_builds()
    {
        var c = Command("RepriceProduct", handler: "Catalogue.ApplyPriceChange", emits: ["Catalogue.ProductRepriced"]);
        Assert.Equal(("Catalogue.ApplyPriceChange", (TransitionDef?)null), (c.Handler, c.Transition));
        Assert.Equal(["Catalogue.ProductRepriced"], c.Emits);
        Assert.Empty(c.Sets);
    }

    [Fact]
    public void A_custom_command_with_only_emits_throws()
    {
        var e = Assert.Throws<ArgumentException>(() => Command("Touch", emits: ["Catalogue.ProductTouched"]));
        Assert.Contains("neither a transition, sets, a handler nor a collection action", e.Message);
    }

    [Fact]
    public void A_command_without_handler_or_emits_has_none()
    {
        var c = Command("DecideProduct", sets: [new SetDef("decidedAt", SetToken.Now)]);
        Assert.Equal((null, 0), (c.Handler, c.Emits.Count));
    }

    [Fact]
    public void Standard_commands_may_declare_a_handler_and_emits()
    {
        var delete = Command("DeleteProduct", handler: "Catalogue.CheckDelete", emits: ["Catalogue.ProductDeleted"], kind: CommandKind.Delete);
        Assert.Equal((CommandKind.Delete, "Catalogue.CheckDelete"), (delete.Kind, delete.Handler));
        Assert.Equal(["Catalogue.ProductDeleted"], delete.Emits);
    }

    [Fact]
    public void Handler_and_emits_must_be_qualified()
    {
        Assert.Throws<ArgumentException>(() => Command("RepriceProduct", handler: "ApplyPriceChange"));
        Assert.Throws<ArgumentException>(() => Command("RepriceProduct", handler: "Catalogue.ApplyPriceChange", emits: ["ProductRepriced"]));
    }

    // ---- events and subscribers ----

    [Fact]
    public void Event_holds_its_fields_in_order()
    {
        var e = new EventDef("ProductRepriced", "catalogue",
            [new EventFieldDef("sku", FieldType.String), new EventFieldDef("price", FieldType.Decimal), new EventFieldDef("percent", FieldType.Decimal)]);
        Assert.Equal("Catalogue.ProductRepriced", e.QualifiedName);
        Assert.Equal(["sku", "price", "percent"], e.Fields.Select(f => f.Name));
        Assert.Equal(FieldType.Decimal, e.Field("price")!.Type);
        Assert.Null(e.Field("missing"));
    }

    [Theory]
    [InlineData(FieldType.Id)]
    [InlineData(FieldType.Enum)]
    [InlineData(FieldType.Ref)]
    public void An_event_field_of_a_record_only_type_throws(FieldType type) =>
        Assert.Throws<ArgumentException>(() => new EventFieldDef("product", type));

    [Fact]
    public void An_event_field_twice_throws() =>
        Assert.Throws<ArgumentException>(() => new EventDef("ProductRepriced", "catalogue",
            [new EventFieldDef("sku", FieldType.String), new EventFieldDef("sku", FieldType.String)]));

    [Fact]
    public void Subscriber_names_must_be_qualified()
    {
        Assert.Throws<ArgumentException>(() => new SubscriberDef("ProductRepriced", "Catalogue.RecordPriceChange", "catalogue"));
        Assert.Throws<ArgumentException>(() => new SubscriberDef("Catalogue.ProductRepriced", "RecordPriceChange", "catalogue"));
    }

    [Fact]
    public void SubscribersOf_returns_manifest_order_then_declaration_order()
    {
        var repriced = new EventDef("ProductRepriced", "catalogue", [new EventFieldDef("sku", FieldType.String)]);
        var inventory = new FeatureDef("inventory", "Inventory", [new EntityDef("inventory", "StockItem", [Field("sku", FieldType.String)])])
        {
            Subscribers =
            [
                new SubscriberDef("Catalogue.ProductRepriced", "Inventory.Reprice", "inventory"),
                new SubscriberDef("Catalogue.ProductArchived", "Inventory.Archive", "inventory"),
                new SubscriberDef("Catalogue.ProductRepriced", "Inventory.Log", "inventory"),
            ],
        };
        var catalogue = new FeatureDef("catalogue", "Catalogue", [new EntityDef("catalogue", "Product", [Field("sku", FieldType.String)])])
        {
            Events = [repriced],
            Subscribers = [new SubscriberDef("Catalogue.ProductRepriced", "Catalogue.RecordPriceChange", "catalogue")],
        };
        var model = new AppModel("shop", "Shop", [inventory, catalogue], new DataSourceDef("default", "sqlite", "data/app.db", null));

        Assert.Equal(["Inventory.Reprice", "Inventory.Log", "Catalogue.RecordPriceChange"],
            model.SubscribersOf("Catalogue.ProductRepriced").Select(s => s.Handler));
        Assert.Equal(["Inventory.Archive"], model.SubscribersOf("Catalogue.ProductArchived").Select(s => s.Handler));
        Assert.Empty(model.SubscribersOf("Catalogue.Missing"));
        Assert.Same(repriced, model.FindEvent("Catalogue.ProductRepriced"));
        Assert.Null(model.FindEvent("Inventory.ProductRepriced"));
        Assert.Equal([repriced], model.Events);
        Assert.Empty(inventory.Events);
    }
}
