using Karu.Extensions.Sdk;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public class EventGenerationTests
{
    internal const string Events = """
        events:
          ProductRepriced:
            fields: {price: decimal, sku: string, quantity: int, active: bool, day: date, at: datetime}
        """;
    const string Contract = "contracts: {RecordChange: {kind: eventHandler, event: ProductRepriced}}";
    const string Implementation = """
        using Karu.Generated.Catalogue;
        using Karu.Extensions.Sdk;
        public sealed class Subscriber : RecordChangeEventSubscriber
        {
            public override SubscriberResult Handle(ProductRepricedEvent e) => SubscriberResult.Ok.Create("PriceChange",
                new System.Collections.Generic.Dictionary<string, object?> { ["price"] = e.Price, ["product"] = e.SourceId });
        }
        public static class Probe
        {
            public static SubscriberResult Run(EventRecord e) => ((IEventSubscriber)new Subscriber()).Handle(e);
            public static bool Identity(EventRecord record)
            {
                var e = ProductRepricedEvent.Wrap(record);
                return object.ReferenceEquals(record, e.Record) && e.Event == "Catalogue.ProductRepriced"
                    && e.SourceEntity == "Catalogue.Product" && e.SourceId == 7 && ProductRepricedEvent.Fields.Price == "price";
            }
            public static object? Read(EventRecord record, string field)
            {
                var e = ProductRepricedEvent.Wrap(record);
                return field switch { "price" => e.Price, "sku" => e.Sku, "quantity" => e.Quantity, "active" => e.Active, "day" => e.Day, _ => e.At };
            }
        }
        """;
    internal static EntitySchema Schema(string name = "Catalogue.ProductRepriced") => new(name,
        [new("price", FieldKind.Decimal), new("sku", FieldKind.String), new("quantity", FieldKind.Int),
            new("active", FieldKind.Bool), new("day", FieldKind.Date), new("at", FieldKind.DateTime)]);

    [Fact]
    public void Subscriber_bridge_preserves_event_identity_source_nullable_fields_and_existing_result()
    {
        var (driver, compilation) = GeneratorTest.Run(Events + "\n" + Contract, Implementation);
        GeneratorTest.Success(driver, compilation);
        var values = new Dictionary<string, object?> { ["price"] = 110.00m, ["sku"] = "TV", ["quantity"] = 3, ["active"] = true,
            ["day"] = new DateOnly(2026, 1, 2), ["at"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) };
        var record = EventRecord.Create(Schema(), "Catalogue.Product", 7, values);
        Assert.Equal(true, GeneratorTest.Invoke(compilation, "Probe", "Identity", record));
        foreach (var (field, value) in values) Assert.Equal(value, GeneratorTest.Invoke(compilation, "Probe", "Read", record, field));
        var missing = EventRecord.Create(Schema(), "Catalogue.Product", 7, new Dictionary<string, object?>());
        foreach (var field in values.Keys) Assert.Null(GeneratorTest.Invoke(compilation, "Probe", "Read", missing, field));
        var result = Assert.IsType<SubscriberResult>(GeneratorTest.Invoke(compilation, "Probe", "Run", record));
        var write = Assert.IsType<CreateWrite>(Assert.Single(result.Writes));
        Assert.Equal("PriceChange", write.Entity);
        Assert.Equal(110m, write.Values["price"]);
        Assert.Equal(7L, write.Values["product"]);
        var error = Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Run",
            EventRecord.Create(Schema("Catalogue.Other"), "Catalogue.Product", 7, values)));
        Assert.Contains("Catalogue.ProductRepriced", error.Message);
        Assert.Contains("Catalogue.Other", error.Message);
    }

    [Fact]
    public void Cross_feature_event_uses_the_supplied_event_type_and_runs_through_the_untyped_interface()
    {
        const string source = """
            using Karu.Extensions.Sdk;
            public sealed class Subscriber : Karu.Generated.Audit.RecordChangeEventSubscriber
            {
                public override SubscriberResult Handle(Karu.Generated.Catalogue.ProductRepricedEvent e) => e.Price == 110m ? SubscriberResult.Ok : SubscriberResult.Fail("price");
            }
            public static class Probe { public static SubscriberResult Run(EventRecord e) => ((IEventSubscriber)new Subscriber()).Handle(e); }
            """;
        var driver = GeneratorTest.Driver(new ModelText("/catalogue.app.yaml", Events),
            new ModelText("/audit.app.yaml", Contract.Replace("event: ProductRepriced", "event: Catalogue.ProductRepriced")));
        driver = driver.RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(source), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
        Assert.Same(SubscriberResult.Ok, GeneratorTest.Invoke(compilation, "Probe", "Run",
            EventRecord.Create(Schema(), "Catalogue.Product", 7, new Dictionary<string, object?> { ["price"] = 110m })));
    }

    [Fact]
    public void Missing_referenced_feature_is_an_error_on_the_event_reference()
    {
        var yaml = Contract.Replace("event: ProductRepriced", "event: Catalogue.ProductRepriced");
        var (driver, _) = GeneratorTest.Run(yaml, path: "/audit.app.yaml");
        var diagnostic = Assert.Single(driver.GetRunResult().Diagnostics);
        Assert.Equal("KARUG002", diagnostic.Id);
        Assert.Equal("Catalogue.ProductRepriced", yaml.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
        Assert.Contains(".app.yaml", diagnostic.GetMessage());
        Assert.Empty(GeneratorTest.Sources(driver));
    }

    [Theory]
    [InlineData("public abstract class Bad : RecordChangeEventSubscriber { public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok; }", "CS0239")]
    [InlineData("public abstract class Bad : RecordChangeEventSubscriber { public override HandlerResult Handle(ProductRepricedEvent e) => HandlerResult.Ok; }", "CS0508")]
    [InlineData("public abstract class Bad : RecordChangeEventSubscriber { public override SubscriberResult Handle(EntityRecord e) => SubscriberResult.Ok; }", "CS0115")]
    public void Wrong_event_override_or_result_and_untyped_bridge_override_fail_compilation(string source, string code)
    {
        var (driver, compilation) = GeneratorTest.Run(Events + "\n" + Contract, "using Karu.Generated.Catalogue; using Karu.Extensions.Sdk; " + source);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Contains(compilation.GetDiagnostics(), d => d.Id == code && d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("record")]
    [InlineData("event")]
    [InlineData("sourceEntity")]
    [InlineData("sourceId")]
    [InlineData("eventName")]
    [InlineData("fields")]
    public void Event_infrastructure_collisions_are_positioned_generator_errors(string field)
    {
        var (driver, _) = GeneratorTest.Run("events: {Changed: {fields: {" + field + ": string}}}");
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "KARUG003");
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "CS8785");
    }
}
