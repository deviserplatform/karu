using Karu.Extensions.Sdk;
using Microsoft.CodeAnalysis;
using Xunit.Abstractions;

namespace Karu.Extensions.Generator.Tests;

public sealed class PortHandlerGenerationTests
{
    const string Yaml = """
        entities:
          Customer:
            fields:
              taxNumber: { type: string }
        ports:
          TaxRegistry:
            kind: connector
            operations:
              Verify: { input: { taxNumber: string }, output: { valid: bool } }
        contracts:
          CheckTaxNumber: { kind: commandHandler, input: Customer, uses: [TaxRegistry] }
          Plain: { kind: commandHandler, input: Customer }
        commands:
          VerifyTaxNumber: { on: Customer, handler: CheckTaxNumber }
          Touch: { on: Customer, handler: Plain }
        """;

    const string Implementation = """
        using Karu.Extensions.Sdk;
        using System;
        using System.Collections.Generic;
        using Karu.Generated.Catalogue;
        public sealed class Checker : CheckTaxNumberCommandHandler
        {
            public override HandlerResult Handle(Customer record, VerifyTaxNumberInput input, HandlerContext context)
                => HandlerResult.Ok.Set(Customer.Fields.TaxNumber, context.Port("TaxRegistry").Port + "/" + context.RequestId);
        }
        public sealed class PlainImpl : PlainCommandHandler
        {
            public override HandlerResult Handle(Customer record, TouchInput input) => HandlerResult.Ok;
        }
        public static class Probe
        {
            public static HandlerResult WithContext(EntityRecord record, EntityRecord input) => ((ICommandHandler)new Checker()).Handle(record, input, new HandlerContext("r-9", n => new Fake(n)));
            public static HandlerResult WithoutContext(EntityRecord record, EntityRecord input) => ((ICommandHandler)new Checker()).Handle(record, input);
        }
        public sealed class Fake(string name) : IPortClient
        {
            public string Port => name;
            public PortValues Call(string operation, IReadOnlyDictionary<string, object?> input) => throw new NotSupportedException();
        }
        """;

    static EntityRecord Record => EntityRecord.Create(new EntitySchema("Catalogue.Customer", [new("taxNumber", FieldKind.String)]), new Dictionary<string, object?>());
    static EntityRecord Input => EntityRecord.Create(new EntitySchema("Catalogue.VerifyTaxNumber", []), new Dictionary<string, object?>());

    [Fact]
    public void Contract_with_uses_has_abstract_context_signature_and_sealed_overrides()
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, Implementation);
        GeneratorTest.Success(driver, compilation);
        var type = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.CheckTaxNumberCommandHandler")!;
        var abstractHandle = Assert.Single(type.GetMembers("Handle").OfType<IMethodSymbol>(), m => m.IsAbstract);
        Assert.Equal(["Customer", "VerifyTaxNumberInput", "HandlerContext"], abstractHandle.Parameters.Select(p => p.Type.Name));
        Assert.Equal(["record", "input", "context"], abstractHandle.Parameters.Select(p => p.Name));
        var sealedOverrides = type.GetMembers("Handle").OfType<IMethodSymbol>().Where(m => m.IsSealed && m.IsOverride).ToArray();
        Assert.Equal([2, 3], sealedOverrides.Select(m => m.Parameters.Length).Order());
        var plain = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.PlainCommandHandler")!;
        Assert.Equal(2, Assert.Single(plain.GetMembers("Handle").OfType<IMethodSymbol>(), m => m.IsAbstract).Parameters.Length);
        Assert.Single(plain.GetMembers("Handle").OfType<IMethodSymbol>(), m => m.IsSealed);
    }

    [Fact]
    public void Context_form_dispatches_with_the_context_and_two_argument_form_throws_the_verbatim_text()
    {
        var (driver, compilation) = GeneratorTest.Run(Yaml, Implementation);
        GeneratorTest.Success(driver, compilation);
        var result = Assert.IsType<HandlerResult>(GeneratorTest.Invoke(compilation, "Probe", "WithContext", Record, Input));
        Assert.Equal(new KeyValuePair<string, object?>("taxNumber", "TaxRegistry/r-9"), Assert.Single(result.Changes));
        var error = Assert.Throws<InvalidOperationException>(() => GeneratorTest.Invoke(compilation, "Probe", "WithoutContext", Record, Input));
        Assert.Equal("Catalogue.CheckTaxNumber uses ports and runs with a context.", error.Message);
    }

    [Fact]
    public void Malformed_uses_does_not_change_emission()
    {
        var yaml = Yaml.Replace("uses: [TaxRegistry]", "uses: TaxRegistry");
        var (_, compilation) = GeneratorTest.Run(yaml);
        var type = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.CheckTaxNumberCommandHandler")!;
        Assert.Equal(2, Assert.Single(type.GetMembers("Handle").OfType<IMethodSymbol>(), m => m.IsAbstract).Parameters.Length);
    }

    [Collection("Consumer processes")]
    public sealed class Consumer(ITestOutputHelper output)
    {
        [Fact]
        public async Task Project_reference_consumer_builds_a_typed_handler_calling_context_port_and_runs()
        {
            using var harness = new ConsumerBuildHarness(output);
            var directory = harness.Consumer(fixture: "fixtures/ports-handler", yamlFile: "customers.app.yaml");
            (await harness.Build(directory)).AssertSuccess();
            (await harness.Execute(directory)).AssertSuccess();
        }
    }
}
