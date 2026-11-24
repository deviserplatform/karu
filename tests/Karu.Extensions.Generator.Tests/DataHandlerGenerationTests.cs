using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public sealed class DataHandlerGenerationTests
{
    [Fact]
    public void A_data_handler_gets_a_typed_context_overload_without_ports()
    {
        const string yaml = """
            entities:
              Item:
                fields:
                  name: { type: string }
            queries:
              Items: { from: Item, select: [id] }
            contracts:
              Work: { kind: commandHandler, input: Item, data: { queries: [Items] } }
            commands:
              Process: { on: Item, handler: Work }
            """;
        const string implementation = """
            using Karu.Extensions.Sdk;
            using Karu.Generated.Catalogue;
            public sealed class Worker : WorkCommandHandler
            {
                public override HandlerResult Handle(Item record, ProcessInput input, HandlerContext context)
                    => HandlerResult.Ok.Set("name", context.User);
            }
            """;
        var (driver, compilation) = GeneratorTest.Run(yaml, implementation);
        GeneratorTest.Success(driver, compilation);
        var type = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.WorkCommandHandler")!;
        var method = Assert.Single(type.GetMembers("Handle").OfType<IMethodSymbol>(), m => m.IsAbstract);
        Assert.Equal("HandlerContext", method.Parameters[2].Type.Name);
    }

    [Fact]
    public void A_handler_on_an_aggregate_root_compiles_and_reads_children_untyped()
    {
        const string yaml = """
            entities:
              Order:
                aggregate: true
                fields:
                  number: { type: string }
                children:
                  lines: OrderLine
              OrderLine:
                fields:
                  quantity: { type: int }
            contracts:
              Rework: { kind: commandHandler, input: Order }
            commands:
              Redo: { on: Order, handler: Rework }
            """;
        const string implementation = """
            using System.Collections.Generic;
            using System.Linq;
            using Karu.Extensions.Sdk;
            using Karu.Generated.Catalogue;
            public sealed class Reworker : ReworkCommandHandler
            {
                public override HandlerResult Handle(Order record, RedoInput input) =>
                    HandlerResult.Ok.SetChildren("lines", record.Record.Children("lines")
                        .Select(l => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["id"] = l.Id, ["quantity"] = 1 }));
            }
            """;
        var (driver, compilation) = GeneratorTest.Run(yaml, implementation);
        GeneratorTest.Success(driver, compilation);
        var order = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.Order")!;
        Assert.Empty(order.GetMembers("Lines"));
    }
}
