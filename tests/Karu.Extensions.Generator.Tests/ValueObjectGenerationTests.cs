using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Karu.Extensions.Sdk;
using Microsoft.CodeAnalysis;
using Xunit.Abstractions;

namespace Karu.Extensions.Generator.Tests;

/// <summary>Value objects in the typed API (add-children-and-value-objects D9): one sealed record per value object,
/// typed value properties on the entity views, a rule written against them, and unchanged output for models without
/// value fields.</summary>
public sealed class ValueObjectGenerationTests
{
    const string Customers = """
        valueObjects:
          Address:
            fields:
              line1:   { type: string, required: true }
              line2:   { type: string }
              country: { type: string, required: true }
              floor:   { type: int }
              movedIn: { type: date }
              fee:     { type: decimal, required: true }
              kind:    { type: enum, values: [Home, Work], required: true }
        entities:
          Customer:
            aggregate: true
            fields:
              name:     { type: string, required: true }
              billing:  { value: Address, required: true }
              shipping: { value: Address }
            children:
              addresses: CustomerAddress
          CustomerAddress:
            fields:
              label:   { type: string, required: true }
              address: { value: Address, required: true }
        contracts:
          NoShippingToXx: { kind: rule, input: Customer }
          MoveBilling:    { kind: commandHandler, input: Customer }
        commands:
          MoveCustomer: { on: Customer, handler: MoveBilling }
        """;

    static readonly string Rule = """
        using Karu.Generated.Customers;
        using Karu.Extensions.Sdk;
        public sealed class NoShippingToXx : NoShippingToXxRule
        {
            public override RuleResult Check(Customer input) =>
                input.Billing.Country == "XX"
                    ? RuleResult.Fail(Customer.Fields.Billing + "." + AddressValue.Fields.Country, "We do not ship to XX.")
                    : RuleResult.Ok;
        }
        public sealed class MoveBilling : MoveBillingCommandHandler
        {
            public override HandlerResult Handle(Customer record, MoveCustomerInput input) =>
                HandlerResult.Ok.Set(Customer.Fields.Billing, (record.Billing with { Floor = 9 }).ToParts());
        }
        """;

    static (GeneratorDriver Driver, Compilation Compilation) Run(string yaml = Customers, string source = "") =>
        GeneratorTest.Run(yaml, source, "/models/customers.app.yaml");

    static EntitySchema CustomerSchema()
    {
        FieldSchema[] parts =
        [
            new("line1", FieldKind.String), new("line2", FieldKind.String), new("country", FieldKind.String), new("floor", FieldKind.Int),
            new("movedIn", FieldKind.Date), new("fee", FieldKind.Decimal), new("kind", FieldKind.Enum),
        ];
        return new EntitySchema("Customers.Customer",
        [
            new("id", FieldKind.Id), new("name", FieldKind.String),
            new("billing", FieldKind.Value, false, "Customers.Address", parts),
            new("shipping", FieldKind.Value, false, "Customers.Address", parts),
        ]);
    }

    static Dictionary<string, object?> Berlin(string country = "DE") => new()
    {
        ["line1"] = "Main 1", ["country"] = country, ["fee"] = 4.5m, ["kind"] = "Home",
    };

    static EntityRecord Record(object? billing, object? shipping = null) => EntityRecord.Create(CustomerSchema(),
        new Dictionary<string, object?> { ["name"] = "Ada", ["billing"] = billing, ["shipping"] = shipping });

    [Fact]
    public void Each_value_object_becomes_a_sealed_record_in_its_features_namespace()
    {
        var (driver, compilation) = Run();
        GeneratorTest.Success(driver, compilation);
        var sources = GeneratorTest.Sources(driver);
        Assert.Contains("Customers.AddressValue.g.cs", sources.Keys);
        Assert.Contains("public sealed record AddressValue(", sources["Customers.AddressValue.g.cs"]);
        Assert.Equal(1, sources.Keys.Count(k => k.EndsWith("Value.g.cs", StringComparison.Ordinal)));
        GeneratorTest.InAssembly(compilation, assembly =>
        {
            var type = assembly.GetType("Karu.Generated.Customers.AddressValue")!;
            Assert.True(type.IsSealed);
            Assert.Equal("Customers.Address", type.GetField("ValueObjectName")!.GetRawConstantValue());
            Assert.Equal(["Line1", "Line2", "Country", "Floor", "MovedIn", "Fee", "Kind"],
                type.GetConstructors().Single().GetParameters().Select(p => p.Name));
            Assert.Equal(["line1", "line2", "country", "floor", "movedIn", "fee", "kind"],
                type.GetNestedType("Fields")!.GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!));
            Assert.True(assembly.GetType("Karu.Generated.Customers.AddressValueKind")!.IsEnum);
            return true;
        });
    }

    [Fact]
    public void A_value_object_used_by_an_optional_field_has_nullable_parts_because_it_may_hold_a_partial_value()
    {
        var (driver, compilation) = Run(source: """
            using Karu.Generated.Customers;
            public static class Probe
            {
                public static string Types(Customer c)
                {
                    AddressValue billing = c.Billing;
                    AddressValue? shipping = c.Shipping;
                    string? country = billing.Country; string? line2 = billing.Line2; int? floor = billing.Floor;
                    System.DateOnly? movedIn = billing.MovedIn; decimal? fee = billing.Fee; AddressValueKind? kind = billing.Kind;
                    return country + (line2 ?? "-") + (floor?.ToString() ?? "-") + fee + kind + movedIn + (shipping is null);
                }
            }
            """);
        GeneratorTest.Success(driver, compilation);
    }

    [Fact]
    public void A_value_object_used_only_by_required_fields_has_non_nullable_required_parts()
    {
        var yaml = """
            valueObjects:
              Address:
                fields:
                  line1:   { type: string, required: true }
                  note:    { type: string }
                  fee:     { type: decimal, required: true }
            entities:
              Customer:
                fields:
                  billing: { value: Address, required: true }
            """;
        var (driver, compilation) = Run(yaml, """
            using Karu.Generated.Customers;
            public static class Probe
            {
                public static string Read(Customer c) { string line1 = c.Billing.Line1; string? note = c.Billing.Note; decimal fee = c.Billing.Fee; return line1 + note + fee; }
            }
            """);
        GeneratorTest.Success(driver, compilation);
    }

    [Fact]
    public void A_typed_optional_value_is_null_when_absent_and_a_required_one_names_itself_when_null()
    {
        var (driver, compilation) = Run(source: """
            using Karu.Generated.Customers;
            using Karu.Extensions.Sdk;
            public static class Probe
            {
                public static object? Shipping(EntityRecord record) { AddressValue? shipping = Customer.Wrap(record).Shipping; return shipping; }
                public static object? Billing(EntityRecord record) { AddressValue billing = Customer.Wrap(record).Billing; return billing; }
                public static object? Country(EntityRecord record) => Customer.Wrap(record).Billing.Country;
                public static object? Kind(EntityRecord record) => Customer.Wrap(record).Billing.Kind;
                public static object? Fee(EntityRecord record) => Customer.Wrap(record).Billing.Fee;
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var record = Record(Berlin());
        Assert.Null(GeneratorTest.Invoke(compilation, "Probe", "Shipping", record));
        Assert.Equal("DE", GeneratorTest.Invoke(compilation, "Probe", "Country", record));
        Assert.Equal("Home", GeneratorTest.Invoke(compilation, "Probe", "Kind", record)!.ToString());
        Assert.Equal(4.5m, GeneratorTest.Invoke(compilation, "Probe", "Fee", record));
        var error = Assert.Throws<InvalidOperationException>(() => GeneratorTest.Invoke(compilation, "Probe", "Billing", Record(null)));
        Assert.Contains("Customers.Customer.billing is required but null", error.Message);
        var shipping = Record(Berlin(), Berlin("FR"));
        Assert.Equal("AddressValue", GeneratorTest.Invoke(compilation, "Probe", "Shipping", shipping)!.GetType().Name);
    }

    [Fact]
    public void A_shipping_value_with_a_missing_part_reads_through_the_nullable_parts()
    {
        var (driver, compilation) = Run(source: """
            using Karu.Generated.Customers;
            using Karu.Extensions.Sdk;
            public static class Probe
            {
                public static object? Fee(EntityRecord record) => Customer.Wrap(record).Shipping!.Fee;
                public static object? Kind(EntityRecord record) => Customer.Wrap(record).Shipping!.Kind;
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var record = Record(Berlin(), new Dictionary<string, object?> { ["line1"] = "Dock 2" });
        Assert.Null(GeneratorTest.Invoke(compilation, "Probe", "Fee", record));
        Assert.Null(GeneratorTest.Invoke(compilation, "Probe", "Kind", record));
    }

    [Fact]
    public void The_generated_value_converts_back_to_parts_for_handler_changes()
    {
        var (driver, compilation) = Run(source: """
            using Karu.Generated.Customers;
            using Karu.Extensions.Sdk;
            public static class Probe
            {
                public static object Parts(EntityRecord record) => (Customer.Wrap(record).Billing with { Floor = 4, Kind = AddressValueKind.Work }).ToParts();
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var parts = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(GeneratorTest.Invoke(compilation, "Probe", "Parts", Record(Berlin()))!);
        Assert.Equal(["line1", "line2", "country", "floor", "movedIn", "fee", "kind"], parts.Keys);
        Assert.Equal(4, parts["floor"]);
        Assert.Equal("Work", parts["kind"]);
        Assert.Equal("DE", parts["country"]);
        Assert.Equal(4.5m, parts["fee"]);
        // The SDK accepts the dictionary as a whole value.
        var back = EntityRecord.Create(CustomerSchema(), new Dictionary<string, object?> { ["billing"] = parts });
        Assert.Equal(4, back.GetValueObject("billing")!.Get<int>("floor"));
    }

    [Fact]
    public void A_rule_reads_the_billing_country_through_the_invoker()
    {
        var (driver, compilation) = Run(source: Rule);
        GeneratorTest.Success(driver, compilation);
        var result = GeneratorTest.InAssembly(compilation, assembly =>
        {
            var rule = (IRule)Activator.CreateInstance(assembly.GetType("NoShippingToXx")!)!;
            var contract = new ContractSchema("Customers.NoShippingToXx", ContractKind.Rule, CustomerSchema(), null);
            var invoker = new InProcessInvoker([new BoundContract(contract, rule)]);
            return (Bad: invoker.InvokeAsync(contract.QualifiedName, Record(Berlin("XX")).ToJson()).GetAwaiter().GetResult(),
                Good: invoker.InvokeAsync(contract.QualifiedName, Record(Berlin()).ToJson()).GetAwaiter().GetResult());
        });
        Assert.False(result.Bad.Valid);
        var error = Assert.Single(result.Bad.Errors);
        Assert.Equal(("billing.country", "We do not ship to XX."), (error.Field, error.Message));
        Assert.True(result.Good.Valid);
    }

    [Fact]
    public void A_typed_handler_sets_the_whole_nested_value()
    {
        var (driver, compilation) = Run(source: Rule);
        GeneratorTest.Success(driver, compilation);
        var commandInput = new EntitySchema("Customers.MoveCustomer", []);
        var changes = GeneratorTest.InAssembly(compilation, assembly =>
        {
            var handler = (ICommandHandler)Activator.CreateInstance(assembly.GetType("MoveBilling")!)!;
            return handler.Handle(Record(Berlin()), EntityRecord.Create(commandInput, new Dictionary<string, object?>())).Changes;
        });
        var (name, value) = Assert.Single(changes);
        Assert.Equal("billing", name);
        Assert.Equal(9, Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(value)["floor"]);
    }

    [Fact]
    public void Child_entities_are_plain_views_without_an_owner_property()
    {
        var (driver, compilation) = Run(source: """
            using Karu.Generated.Customers;
            public static class Probe { public static AddressValue Address(CustomerAddress a) => a.Address; public static string Label(CustomerAddress a) => a.Label; }
            """);
        GeneratorTest.Success(driver, compilation);
        GeneratorTest.InAssembly(compilation, assembly =>
        {
            var view = assembly.GetType("Karu.Generated.Customers.CustomerAddress")!;
            Assert.Null(view.GetProperty("Customer"));
            Assert.Null(assembly.GetType("Karu.Generated.Customers.Customer")!.GetProperty("Addresses"));
            return true;
        });
    }

    [Theory]
    [InlineData("entities: {Customer: {fields: {billing: {value: Missing}}}}", "KARUG002")]
    [InlineData("valueObjects: {Address: {fields: {owner: {ref: Customer}}}}\nentities: {Customer: {}}", "KARUG002")]
    [InlineData("valueObjects: {Address: {fields: {nested: {value: Address}}}}", "KARUG002")]
    [InlineData("valueObjects: {Address: {fields: {record: {type: string}}}}", "KARUG003")]
    [InlineData("valueObjects: {Address: {fields: {from: {type: string}}}}", "KARUG003")]
    [InlineData("valueObjects: {Address: {fields: {a: {type: string}}}}\nentities: {AddressValue: {}}", "KARUG003")]
    [InlineData("valueObjects: {Address: {fields: {a: {type: string}}}}\nentities: {Customer: {}}\ncommands: {Change: {on: Customer, input: {billing: {value: Address}}}}", "KARUG002")]
    [InlineData("valueObjects: {Address: {fields: {a: {type: string}}}}\nentities: {Customer: {fields: {billing: {value: Address, required: maybe}}}}", "KARUG002")]
    public void Unsupported_value_shapes_are_generator_diagnostics_not_crashes(string yaml, string id)
    {
        var (driver, _) = Run(yaml);
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == id);
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "CS8785");
    }

    [Fact]
    public void A_value_object_of_another_feature_is_referenced_by_its_qualified_name()
    {
        var shared = new ModelText("/models/customers.app.yaml", "valueObjects: {Address: {fields: {city: {type: string, required: true}}}}");
        var orders = new ModelText("/models/orders.app.yaml", "entities: {Order: {fields: {ship: {value: Customers.Address, required: true}}}}");
        var driver = GeneratorTest.Driver(shared, orders).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation("""
            public static class Probe { public static string City(Karu.Generated.Orders.Order o) => o.Ship.City; }
            """), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
        var unqualified = new ModelText("/models/orders.app.yaml", "entities: {Order: {fields: {ship: {value: Address}}}}");
        var rejected = GeneratorTest.Driver(shared, unqualified).RunGenerators(GeneratorTest.Compilation());
        Assert.Contains(rejected.GetRunResult().Diagnostics, d => d.Id == "KARUG002" && d.GetMessage().Contains("unresolved value object 'Address'"));
    }

    // --- existing output is unchanged ---

    [Fact]
    public void Generated_output_for_the_sample_contracts_is_unchanged()
    {
        var repo = ConsumerBuildHarness.FindRepo();
        var files = Directory.GetFiles(Path.Combine(repo, "samples/backoffice/features"), "*.app.yaml", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal).Select(f => new ModelText(f, File.ReadAllText(f))).ToArray();
        Assert.NotEmpty(files);
        var driver = GeneratorTest.Driver(files).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(), out var compilation, out _);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        var actual = GeneratorTest.Sources(driver).ToDictionary(s => s.Key, s => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.Value))));
        if (Environment.GetEnvironmentVariable("KARU_GOLDEN_OUT") is { Length: > 0 } output)
            File.WriteAllText(output, JsonSerializer.Serialize(actual.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value), new JsonSerializerOptions { WriteIndented = true }));
        var golden = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repo, "tests/Karu.Extensions.Generator.Tests/golden/sample-generated-sha256.json")))!;
        // A model that adds features later may add files; every file recorded here keeps its exact text.
        Assert.NotEmpty(golden);
        foreach (var (hint, hash) in golden)
        {
            Assert.True(actual.ContainsKey(hint), "missing generated file " + hint);
            Assert.True(hash == actual[hint], hint + " changed");
        }
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    // --- a consumer project builds and runs it ---

    [Collection("Consumer processes")]
    public sealed class Consumer(ITestOutputHelper output)
    {
        [Fact]
        public async Task A_consumer_builds_and_runs_a_rule_against_the_generated_value_record()
        {
            using var harness = new ConsumerBuildHarness(output);
            var directory = harness.Consumer();
            File.WriteAllText(Path.Combine(directory, "catalogue.app.yaml"), """
                valueObjects:
                  Address:
                    fields:
                      line1:   { type: string, required: true }
                      country: { type: string, required: true }
                entities:
                  Customer:
                    fields:
                      billing: { value: Address, required: true }
                contracts:
                  NoXx: { kind: rule, input: Customer }
                """);
            File.WriteAllText(Path.Combine(directory, "Program.cs"), """
                using Karu.Extensions.Sdk;
                using Karu.Generated.Catalogue;

                var schema = new EntitySchema("Catalogue.Customer", [new("billing", FieldKind.Value, false, "Catalogue.Address",
                    [new("line1", FieldKind.String), new("country", FieldKind.String)])]);
                var bad = EntityRecord.Create(schema, new Dictionary<string, object?>
                    { ["billing"] = new Dictionary<string, object?> { ["line1"] = "Main 1", ["country"] = "XX" } });
                var result = ((IRule)new NoXx()).Check(bad);
                if (result.Valid || result.Errors.Single().Field != "billing.country") return 1;
                if (bad.ToJson().GetRawText() != "{\"billing\":{\"line1\":\"Main 1\",\"country\":\"XX\"}}") return 2;
                Console.WriteLine("Value record rule ran.");
                return 0;

                public sealed class NoXx : NoXxRule
                {
                    public override RuleResult Check(Customer input) =>
                        input.Billing.Country == "XX" ? RuleResult.Fail("billing." + AddressValue.Fields.Country, "no") : RuleResult.Ok;
                }
                """);
            (await harness.Build(directory)).AssertSuccess();
            var run = await harness.Execute(directory);
            run.AssertSuccess();
            Assert.Contains("Value record rule ran.", run.Output);
        }
    }
}
