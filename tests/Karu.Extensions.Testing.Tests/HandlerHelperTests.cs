using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing.Tests;

/// <summary>Input, Handle, Event and Dispatch over the handlers fixture of Karu.Extensions.Tests and its extension
/// assembly (add-handlers-and-events design D9).</summary>
public class HandlerHelperTests
{
    static readonly string HandlersModel = Path.Combine(FindRepoRoot(), "tests", "Karu.Extensions.Tests", "fixtures", "handlers");

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static ExtensionTestHost Host() => ExtensionTestHost.Load(HandlersModel, typeof(Handlers.Extensions.ApplyPriceChange).Assembly);

    static EventRecord Repriced(ExtensionTestHost host) =>
        host.Event("Catalogue.ProductRepriced", sourceId: 7, new() { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });

    // 7.1 Input and Handle

    [Fact]
    public void Unit_test_of_a_handler()
    {
        var host = Host();
        var product = host.Record("Catalogue.Product", new() { ["price"] = 200.00m });
        var input = host.Input("Catalogue.RepriceProduct", new() { ["percent"] = -12.5m });
        var outcome = host.Handle("Catalogue.RepriceProduct", product, input);
        Assert.True(outcome.Valid);
        Assert.Empty(outcome.Errors);
        var change = Assert.Single(outcome.Changes);
        Assert.Equal("price", change.Key);
        Assert.Equal(175.00m, Assert.IsType<decimal>(change.Value));
    }

    [Fact]
    public void Input_is_named_by_the_command_and_holds_only_its_inputs()
    {
        var host = Host();
        var input = host.Input("Catalogue.DiscountProduct", new() { ["percent"] = 10m });
        Assert.Equal("Catalogue.DiscountProduct", input.Entity);
        Assert.Equal(10m, input.Get<decimal>("percent"));
        Assert.True(input.IsNull("reason"));
        Assert.Null(input.Schema.IdField);
        Assert.Empty(host.Input("Catalogue.UpdateBrand", new()).Schema.Fields);
    }

    [Fact]
    public void Input_built_with_a_misspelt_name_gets_the_did_you_mean_message()
    {
        var host = Host();
        var e = Assert.Throws<UnknownFieldException>(() => host.Input("Catalogue.RepriceProduct", new() { ["percnt"] = 10m }));
        var command = host.Model.Commands.Single(c => c.QualifiedName == "Catalogue.RepriceProduct");
        var sdk = Assert.Throws<UnknownFieldException>(() =>
            EntityRecord.Create(SchemaMap.CommandInput(command), new Dictionary<string, object?> { ["percnt"] = 10m }));
        Assert.Equal(sdk.Message, e.Message);
        Assert.Contains("'percnt'", e.Message);
        Assert.Contains("Did you mean 'percent'?", e.Message);
    }

    [Fact]
    public void Input_of_an_unknown_command_suggests_the_closest()
    {
        var e = Assert.Throws<ExtensionTestException>(() => Host().Input("Catalogue.RepriceProdukt", new()));
        Assert.Equal("The model declares no command 'Catalogue.RepriceProdukt'. Did you mean 'Catalogue.RepriceProduct'?", e.Message);
    }

    [Fact]
    public void A_command_without_a_handler_throws()
    {
        var host = Host();
        var brand = host.Record("Catalogue.Brand", new() { ["name"] = "Acme" });
        var e = Assert.Throws<ExtensionTestException>(() =>
            host.Handle("Catalogue.UpdateBrand", brand, host.Input("Catalogue.UpdateBrand", new())));
        Assert.Equal("Command 'Catalogue.UpdateBrand' has no handler.", e.Message);
        Assert.Empty(e.Diagnostics);
    }

    [Fact]
    public void A_shared_handler_gets_each_command_and_its_errors_come_back()
    {
        var host = Host();
        var product = host.Record("Catalogue.Product", new() { ["price"] = 200.00m });
        var discounted = host.Handle("Catalogue.DiscountProduct", product,
            host.Input("Catalogue.DiscountProduct", new() { ["percent"] = 10m, ["reason"] = "clearance" }));
        Assert.Equal(180.00m, Assert.Single(discounted.Changes).Value);

        var refused = host.Handle("Catalogue.DiscountProduct", product, host.Input("Catalogue.DiscountProduct", new() { ["percent"] = 10m }));
        Assert.False(refused.Valid);
        Assert.Empty(refused.Changes);
        var error = Assert.Single(refused.Errors);
        Assert.Null(error.Field);
        Assert.Equal("A discount needs a reason.", error.Message);
    }

    [Fact]
    public void A_handler_failure_throws_with_the_failure_text()
    {
        var host = Host();
        var product = host.Record("Catalogue.Product", new() { ["price"] = 200.00m });
        Assert.Equal("Contract 'Catalogue.ThrowsInHandle' failed: boom", Assert.Throws<ExtensionTestException>(() =>
            host.Handle("Catalogue.CrashProduct", product, host.Input("Catalogue.CrashProduct", new()))).Message);
        Assert.Equal("Contract 'Catalogue.SetsPrise' failed: the handler changed 'prise', which 'Catalogue.Product' does not have.",
            Assert.Throws<ExtensionTestException>(() =>
                host.Handle("Catalogue.ChangePrise", product, host.Input("Catalogue.ChangePrise", new()))).Message);
    }

    [Fact]
    public void Misused_handle_throws()
    {
        var host = Host();
        var product = host.Record("Catalogue.Product", new() { ["price"] = 200.00m });
        var brand = host.Record("Catalogue.Brand", new() { ["name"] = "Acme" });
        var input = host.Input("Catalogue.RepriceProduct", new() { ["percent"] = 10m });
        Assert.Equal("Command 'Catalogue.RepriceProduct' runs on a Catalogue.Product record, not a Catalogue.Brand record.",
            Assert.Throws<ExtensionTestException>(() => host.Handle("Catalogue.RepriceProduct", brand, input)).Message);
        Assert.Equal("Command 'Catalogue.RepriceProduct' takes its own input, not the input of 'Catalogue.DiscountProduct'; build it with Input(\"Catalogue.RepriceProduct\", …).",
            Assert.Throws<ExtensionTestException>(() => host.Handle("Catalogue.RepriceProduct", product,
                host.Input("Catalogue.DiscountProduct", new() { ["percent"] = 10m }))).Message);
        Assert.Equal("Contract 'Catalogue.ApplyPriceChange' is a command handler; use Handle with a command that names it, not Check.",
            Assert.Throws<ExtensionTestException>(() => host.Check("Catalogue.ApplyPriceChange", product)).Message);
        Assert.Equal("Contract 'Catalogue.IsPremium' is a calculation; use Calculate, not Dispatch.",
            Assert.Throws<ExtensionTestException>(() => host.Dispatch("Catalogue.IsPremium", Repriced(host))).Message);
    }

    // 7.2 Event and Dispatch

    [Fact]
    public void Event_is_filled_by_name_with_its_source()
    {
        var host = Host();
        var e = Repriced(host);
        Assert.Equal("Catalogue.ProductRepriced", e.Event);
        Assert.Equal("Catalogue.Product", e.SourceEntity);
        Assert.Equal(7, e.SourceId);
        Assert.Equal(110.00m, e.Get<decimal>("price"));
        Assert.Equal("Catalogue.Brand", host.Event("Catalogue.ProductRepriced", 3, new(), sourceEntity: "Catalogue.Brand").SourceEntity);
        Assert.Contains("Did you mean 'price'?", Assert.Throws<UnknownFieldException>(() =>
            host.Event("Catalogue.ProductRepriced", 7, new() { ["prise"] = 1m })).Message);
        Assert.Equal("The model declares no event 'Catalogue.ProductRepricd'. Did you mean 'Catalogue.ProductRepriced'?",
            Assert.Throws<ExtensionTestException>(() => host.Event("Catalogue.ProductRepricd", 7, new())).Message);
    }

    [Fact]
    public void Unit_test_of_a_subscriber()
    {
        var host = Host();
        var outcome = host.Dispatch("Catalogue.RecordPriceChange", Repriced(host));
        Assert.True(outcome.Valid);
        Assert.Null(outcome.Refusal);
        var create = Assert.IsType<CreateWrite>(Assert.Single(outcome.Writes));
        Assert.Equal("Catalogue.PriceChange", create.Entity);
        Assert.Equal(["product", "price", "percent"], create.Values.Keys);
        Assert.Equal(7L, Assert.IsType<long>(create.Values["product"]));
        Assert.Equal(110.00m, Assert.IsType<decimal>(create.Values["price"]));
        Assert.Equal(10m, Assert.IsType<decimal>(create.Values["percent"]));
    }

    [Fact]
    public void Writes_come_back_in_order_qualified_and_typed()
    {
        var host = Host();
        var outcome = host.Dispatch("Catalogue.RecordsAndDiscounts", Repriced(host));
        Assert.Collection(outcome.Writes,
            w =>
            {
                var create = Assert.IsType<CreateWrite>(w);
                Assert.Equal("Catalogue.PriceChange", create.Entity);
                Assert.Equal(7L, create.Values["product"]);
            },
            w =>
            {
                var run = Assert.IsType<RunWrite>(w);
                Assert.Equal("Catalogue.DiscountProduct", run.Command);
                Assert.Equal(7L, run.Id);
                Assert.Equal(5m, Assert.IsType<decimal>(run.Input["percent"]));
                Assert.Equal("follow-up", run.Input["reason"]);
            });
    }

    [Fact]
    public void A_refusal_comes_back()
    {
        var host = Host();
        var outcome = host.Dispatch("Catalogue.RefusesPriceChange", Repriced(host));
        Assert.False(outcome.Valid);
        Assert.Empty(outcome.Writes);
        Assert.Equal("Prices are frozen.", outcome.Refusal);
    }

    [Fact]
    public void A_subscriber_failure_throws_with_the_failure_text()
    {
        var host = Host();
        var e = Assert.Throws<ExtensionTestException>(() => host.Dispatch("Catalogue.CreatesOrder", Repriced(host)));
        Assert.Equal("Contract 'Catalogue.CreatesOrder' failed: a subscriber writes in its own feature 'catalogue' only; it wrote 'Orders.Order'.", e.Message);
        Assert.Empty(e.Diagnostics);
    }

    [Fact]
    public void Misused_dispatch_throws()
    {
        var host = Host();
        Assert.Equal("Contract 'Catalogue.RecordPriceChange' is an event handler; use Dispatch, not Check.",
            Assert.Throws<ExtensionTestException>(() =>
                host.Check("Catalogue.RecordPriceChange", host.Record("Catalogue.Product", new())))
            .Message);
        Assert.Equal("The model declares no contract 'Catalogue.RecordPriceChang'. Did you mean 'Catalogue.RecordPriceChange'?",
            Assert.Throws<ExtensionTestException>(() => host.Dispatch("Catalogue.RecordPriceChang", Repriced(host))).Message);
    }
}
