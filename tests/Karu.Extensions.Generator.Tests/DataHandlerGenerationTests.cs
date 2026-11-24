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

}
