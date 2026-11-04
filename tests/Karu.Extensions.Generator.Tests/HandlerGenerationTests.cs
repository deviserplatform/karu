using Karu.Extensions.Sdk;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public class HandlerGenerationTests
{
    internal const string Yaml = """
        entities:
          Product:
            fields:
              count: { type: int }
        commands:
          ReceiveStock:
            on: Product
            input: {quantity: {type: int, required: true}}
            handler: Stock
          AdjustStock:
            on: Product
            input: {quantity: {type: int, required: true}, reason: {type: string, required: true}}
            handler: Catalogue.Stock
          ClearStock:
            on: Product
            kind: update
            handler: Stock
        contracts:
          Stock: {kind: commandHandler, input: Product}
          Idle: {kind: commandHandler, input: Product}
        """;

    internal const string Implementation = """
        using Karu.Extensions.Sdk;
        using Karu.Generated.Catalogue;
        public sealed class StockImpl : StockCommandHandler
        {
            public override HandlerResult Handle(Product record, ReceiveStockInput input) => HandlerResult.Ok.Set(Product.Fields.Count, input.Quantity);
            public override HandlerResult Handle(Product record, AdjustStockInput input) => HandlerResult.Ok.Set(Product.Fields.Count, input.Quantity + input.Reason.Length);
            public override HandlerResult Handle(Product record, ClearStockInput input) => HandlerResult.Ok;
        }
        public sealed class IdleImpl : IdleCommandHandler { }
        public static class Probe
        {
            public static HandlerResult Run(EntityRecord record, EntityRecord input) => ((ICommandHandler)new StockImpl()).Handle(record, input);
            public static HandlerResult Idle(EntityRecord record, EntityRecord input) => ((ICommandHandler)new IdleImpl()).Handle(record, input);
            public static object Wrap(EntityRecord input) => ReceiveStockInput.Wrap(input);
        }
        """;

    internal static EntityRecord Record => EntityRecord.Create(new EntitySchema("Catalogue.Product", [new("count", FieldKind.Int)]), new Dictionary<string, object?>());
    internal static EntityRecord Input(string name, IReadOnlyDictionary<string, object?>? values = null)
    {
        FieldSchema[] fields = name switch
        {
            "ReceiveStock" => [new("quantity", FieldKind.Int)],
            "AdjustStock" => [new("quantity", FieldKind.Int), new("reason", FieldKind.String)], _ => []
        };
        return EntityRecord.Create(new EntitySchema("Catalogue." + name, fields), values ?? new Dictionary<string, object?>());
    }

    [Fact]
    public void Shared_handler_dispatches_distinct_typed_inputs_and_empty_standard_input()
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, Implementation);
        GeneratorTest.Success(driver, compilation);
        var received = Assert.IsType<HandlerResult>(GeneratorTest.Invoke(compilation, "Probe", "Run", Record, Input("ReceiveStock", new Dictionary<string, object?> { ["quantity"] = 3 })));
        var adjusted = Assert.IsType<HandlerResult>(GeneratorTest.Invoke(compilation, "Probe", "Run", Record, Input("AdjustStock", new Dictionary<string, object?> { ["quantity"] = 4, ["reason"] = "fix" })));
        Assert.Equal(new KeyValuePair<string, object?>("count", 3), Assert.Single(received.Changes));
        Assert.Equal(new KeyValuePair<string, object?>("count", 7), Assert.Single(adjusted.Changes));
        Assert.Same(HandlerResult.Ok, GeneratorTest.Invoke(compilation, "Probe", "Run", Record, Input("ClearStock")));
        var standard = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.ClearStockInput")!;
        Assert.Equal(["Record"], standard.GetMembers().OfType<IPropertySymbol>().Select(p => p.Name));
        Assert.Empty(standard.GetTypeMembers("Fields").Single().GetMembers().OfType<IFieldSymbol>());
    }

    [Fact]
    public void Unknown_command_wrong_entity_and_wrong_input_wrapping_identify_qualified_names()
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, Implementation);
        GeneratorTest.Success(driver, compilation);
        var error = Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Run", Record, Input("Other")));
        Assert.Contains("Catalogue.Stock", error.Message);
        Assert.Contains("Catalogue.Other", error.Message);
        error = Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Wrap", Input("Other")));
        Assert.Contains("Catalogue.ReceiveStock", error.Message);
        Assert.Contains("Catalogue.Other", error.Message);
        error = Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Run", Input("Other"), Input("ReceiveStock")));
        Assert.Contains("Catalogue.Product", error.Message);
    }

    [Fact]
    public void Required_command_input_null_reports_the_specific_qualified_field()
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, Implementation);
        GeneratorTest.Success(driver, compilation);
        var error = Assert.Throws<InvalidOperationException>(() => GeneratorTest.Invoke(compilation, "Probe", "Run", Record, Input("ReceiveStock")));
        Assert.Contains("Catalogue.ReceiveStock.quantity", error.Message);
    }

    [Fact]
    public void Unused_handler_stays_abstract_attributed_and_rejects_invocation()
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, Implementation);
        GeneratorTest.Success(driver, compilation);
        var error = Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Idle", Record, Input("ReceiveStock")));
        Assert.Contains("Catalogue.Idle", error.Message);
        GeneratorTest.InAssembly(compilation, assembly =>
        {
            var type = assembly.GetType("Karu.Generated.Catalogue.IdleCommandHandler")!;
            Assert.True(type.IsAbstract);
            Assert.Equal("Catalogue.Idle", Assert.IsType<KaruContractAttribute>(Assert.Single(type.GetCustomAttributes(typeof(KaruContractAttribute), false))).QualifiedName);
            Assert.True(type.GetMethod("Handle", [typeof(EntityRecord), typeof(EntityRecord)])!.IsFinal);
            return true;
        });
    }

    [Theory]
    [InlineData("public sealed class Bad : StockCommandHandler { public override HandlerResult Handle(Product p, ReceiveStockInput i) => HandlerResult.Ok; }", "CS0534")]
    [InlineData("public abstract class Bad : StockCommandHandler { public override HandlerResult Handle(ReceiveStockInput p, Product i) => HandlerResult.Ok; }", "CS0115")]
    [InlineData("public abstract class Bad : StockCommandHandler { public override SubscriberResult Handle(Product p, ReceiveStockInput i) => SubscriberResult.Ok; }", "CS0508")]
    [InlineData("public static class Bad { public static string Read(ReceiveStockInput i) => i.Reason; }", "CS1061")]
    public void Missing_or_wrong_typed_overrides_and_unshared_input_members_fail_compilation(string source, string code)
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, "using Karu.Extensions.Sdk; using Karu.Generated.Catalogue; " + source);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Contains(compilation.GetDiagnostics(), d => d.Id == code && d.Severity == DiagnosticSeverity.Error);
    }
}