using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The handler, event and subscriber keywords (add-handlers-and-events group 1): the schema error of
/// evt-schema-ref-type, and the metamodel built from evt-valid and evt-two-features. The rules for these keywords
/// (KARU921-927, KARU807 counting handler) are tested in EventRuleTests and HandlerRuleTests.</summary>
public class EventSchemaTests
{
    const string AppFile = "features/catalogue/catalogue.app.yaml";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>Builds evt-valid, which loads with no diagnostic (group 4's rules included).</summary>
    static AppModel BuildValid()
    {
        var loaded = ModelLoader.Load(Fixture("evt-valid"));
        Assert.Empty(loaded.Diagnostics);
        return MetamodelBuilder.Build(loaded).Model!;
    }

    [Fact]
    public void Reference_type_in_an_event_is_a_schema_error_listing_the_six_types()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("evt-schema-ref-type")).Diagnostics);
        Assert.Equal((Severity.Error, AppFile, 10, 16, Codes.NotAllowedValue), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.StartsWith("'ref' is not allowed as", d.Message);
        Assert.EndsWith("Use one of: string, int, decimal, bool, date, datetime", d.Message);
    }

    [Fact]
    public void Valid_events_fixture_has_no_schema_error()
    {
        var loaded = ModelLoader.Load(Fixture("evt-valid"));
        Assert.DoesNotContain(loaded.Diagnostics, d => d.Code.StartsWith("KARU2", StringComparison.Ordinal));
        Assert.DoesNotContain(loaded.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Handler_contract_loads()
    {
        var model = BuildValid();
        var feature = Assert.Single(model.Features);
        Assert.Equal(["Catalogue.ApplyPriceChange", "Catalogue.RecordPriceChange"], feature.Contracts.Select(c => c.QualifiedName));
        var handler = model.FindContract("Catalogue.ApplyPriceChange")!;
        Assert.Equal((ContractKind.CommandHandler, "Catalogue.Product", true, (string?)null, (FieldType?)null),
            (handler.Kind, handler.Input, handler.HasInput, handler.Event, handler.Output));
        Assert.Empty(handler.Reads);
    }

    [Fact]
    public void Event_handler_contract_loads()
    {
        var subscriber = BuildValid().FindContract("Catalogue.RecordPriceChange")!;
        Assert.Equal((ContractKind.EventHandler, "Catalogue.ProductRepriced", "", false, (FieldType?)null),
            (subscriber.Kind, subscriber.Event, subscriber.Input, subscriber.HasInput, subscriber.Output));
    }

    [Fact]
    public void Events_load()
    {
        var model = BuildValid();
        var e = Assert.Single(Assert.Single(model.Features).Events);
        Assert.Same(e, model.FindEvent("Catalogue.ProductRepriced"));
        Assert.Equal(e, Assert.Single(model.Events));
        Assert.Equal(("ProductRepriced", "catalogue", "Catalogue.ProductRepriced"), (e.Name, e.Feature, e.QualifiedName));
        Assert.Equal([("sku", FieldType.String), ("price", FieldType.Decimal), ("percent", FieldType.Decimal)],
            e.Fields.Select(f => (f.Name, f.Type)));
        Assert.Null(model.FindEvent("ProductRepriced"));
    }

    [Fact]
    public void Command_handler_and_emits_load()
    {
        var command = BuildValid().FindCommand("catalogue", "RepriceProduct")!;
        Assert.Equal((CommandKind.Custom, "Catalogue.ApplyPriceChange", (TransitionDef?)null), (command.Kind, command.Handler, command.Transition));
        Assert.Equal(["Catalogue.ProductRepriced"], command.Emits);
        Assert.Empty(command.Sets);
        Assert.Equal(["percent"], command.Input.Select(f => f.Name));
    }

    [Fact]
    public void Subscriber_loads()
    {
        var model = BuildValid();
        var s = Assert.Single(Assert.Single(model.Features).Subscribers);
        Assert.Equal(("Catalogue.ProductRepriced", "Catalogue.RecordPriceChange", "catalogue"), (s.Event, s.Handler, s.Feature));
        Assert.Equal([s], model.SubscribersOf("Catalogue.ProductRepriced"));
        Assert.Empty(model.SubscribersOf("Catalogue.ProductDiscontinued"));
    }

    [Fact]
    public void Subscriber_in_another_feature_is_built_in_model_order()
    {
        var build = MetamodelBuilder.Build(Fixture("evt-two-features"));
        Assert.Empty(build.Diagnostics);
        var model = build.Model!;
        Assert.Equal(["inventory", "orders"], model.Features.Select(f => f.Name));
        Assert.Equal(["Inventory.ReserveStockForOrder", "Inventory.LogOrderApproval", "Orders.RecordApproval"],
            model.SubscribersOf("Orders.OrderApproved").Select(s => s.Handler));
        Assert.Equal(["inventory", "inventory", "orders"], model.SubscribersOf("Orders.OrderApproved").Select(s => s.Feature));
        Assert.Equal("Orders.OrderApproved", model.FindContract("Inventory.ReserveStockForOrder")!.Event);

        var approve = model.FindCommand("orders", "ApproveOrder")!;
        Assert.Equal(["Orders.OrderApproved"], approve.Emits);
        Assert.Null(approve.Handler);
        Assert.Equal([("orderNo", FieldType.String), ("approvedAt", FieldType.DateTime)],
            model.FindEvent("Orders.OrderApproved")!.Fields.Select(f => (f.Name, f.Type)));
        Assert.Empty(model.Features[0].Events);
    }

    [Fact]
    public void A_model_without_events_has_none()
    {
        var model = MetamodelBuilder.Build(Fixture("valid")).Model!;
        Assert.Empty(model.Events);
        Assert.All(model.Features, f => Assert.Empty(f.Subscribers));
        Assert.All(model.Commands, c => Assert.Equal((null, 0), (c.Handler, c.Emits.Count)));
    }

    // Contract shapes the metamodel cannot hold, which group 4's KARU901 refuses: the builder throws "Unvalidated ...".
    [Theory]
    [InlineData("RecordPriceChange: { kind: eventHandler, event: ProductRepriced }", "RecordPriceChange: { kind: eventHandler, event: ProductRepriced, input: Product }")]
    [InlineData("RecordPriceChange: { kind: eventHandler, event: ProductRepriced }", "RecordPriceChange: { kind: eventHandler }")]
    [InlineData("ApplyPriceChange:  { kind: commandHandler, input: Product }", "ApplyPriceChange: { kind: commandHandler }")]
    [InlineData("ApplyPriceChange:  { kind: commandHandler, input: Product }", "ApplyPriceChange: { kind: commandHandler, input: Product, output: decimal }")]
    [InlineData("ApplyPriceChange:  { kind: commandHandler, input: Product }", "ApplyPriceChange: { kind: rule, input: Product, event: ProductRepriced }")]
    [InlineData("ApplyPriceChange:  { kind: commandHandler, input: Product }", "ApplyPriceChange: { kind: calculation, output: bool }")]
    public void Unvalidated_contract_shape_throws(string from, string to)
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-evt-unvalidated-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var file in Directory.GetFiles(Fixture("evt-valid"), "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(dir, Path.GetRelativePath(Fixture("evt-valid"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            var app = Path.Combine(dir, AppFile);
            var text = File.ReadAllText(app);
            Assert.Contains(from, text);
            File.WriteAllText(app, text.Replace(from, to));
            var loaded = ModelLoader.Load(dir);
            loaded.Diagnostics.Clear();
            var e = Assert.Throws<InvalidOperationException>(() => MetamodelBuilder.Build(loaded));
            Assert.StartsWith("Unvalidated", e.Message);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
