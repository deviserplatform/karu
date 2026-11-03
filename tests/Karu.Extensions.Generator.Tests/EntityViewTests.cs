using Karu.Extensions.Sdk;

namespace Karu.Extensions.Generator.Tests;

public class EntityViewTests
{
    [Theory]
    [InlineData("string", "string", FieldKind.String)]
    [InlineData("int", "int", FieldKind.Int)]
    [InlineData("decimal", "decimal", FieldKind.Decimal)]
    [InlineData("bool", "bool", FieldKind.Bool)]
    [InlineData("date", "System.DateOnly", FieldKind.Date)]
    [InlineData("datetime", "System.DateTime", FieldKind.DateTime)]
    [InlineData("ref", "Karu.Extensions.Sdk.RecordRef", FieldKind.Ref)]
    [InlineData("enum", "Karu.Generated.Catalogue.ProductRequired", FieldKind.Enum)]
    public void Required_and_optional_types_execute_and_required_null_is_field_specific(string modelType, string clrType, FieldKind kind)
    {
        var declaration = modelType == "ref" ? "ref: Product" : "type: " + modelType + (modelType == "enum" ? ", values: [Active]" : "");
        var yaml = "entities:\n  Product:\n    fields:\n      required: { " + declaration + ", required: true }\n      optional: { " + declaration + " }\n";
        var optionalType = modelType == "enum" ? "Karu.Generated.Catalogue.ProductOptional" : clrType;
        var (driver, compilation) = GeneratorTest.Run(yaml, $$"""
            using Karu.Generated.Catalogue;
            using Karu.Extensions.Sdk;
            public static class Probe
            {
                public static object? Required(EntityRecord record) { {{clrType}} value = Product.Wrap(record).Required; return value; }
                public static object? Optional(EntityRecord record) { {{optionalType}}? value = Product.Wrap(record).Optional; return value; }
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var schema = new EntitySchema("Catalogue.Product", [new("required", kind), new("optional", kind)]);
        var missing = EntityRecord.Create(schema, new Dictionary<string, object?>());
        Assert.Null(GeneratorTest.Invoke(compilation, "Probe", "Optional", missing));
        var error = Assert.Throws<InvalidOperationException>(() => GeneratorTest.Invoke(compilation, "Probe", "Required", missing));
        Assert.Contains("Catalogue.Product.required", error.Message);
        object value = kind switch
        {
            FieldKind.String => "hello", FieldKind.Int => 42, FieldKind.Decimal => 1299.123456789012345678m,
            FieldKind.Bool => true, FieldKind.Date => new DateOnly(2026, 1, 2),
            FieldKind.DateTime => new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            FieldKind.Ref => new RecordRef(3, "Lumina"), _ => "Active"
        };
        var populated = EntityRecord.Create(schema, new Dictionary<string, object?> { ["required"] = value, ["optional"] = value });
        Assert.Equal(value.ToString(), GeneratorTest.Invoke(compilation, "Probe", "Required", populated)!.ToString());
        Assert.Equal(value.ToString(), GeneratorTest.Invoke(compilation, "Probe", "Optional", populated)!.ToString());
    }

    [Fact]
    public void Optional_defaults_do_not_become_nonnullable_and_computed_restrictions_survive()
    {
        var (driver, compilation) = GeneratorTest.Run("entities: {Product: {fields: {value: {type: int, default: 3}, premium: {type: bool, computed: IsPremium}}}}", """
            using Karu.Generated.Catalogue;
            using Karu.Extensions.Sdk;
            public static class Probe
            {
                public static int? Optional(EntityRecord r) => Product.Wrap(r).Value;
                public static bool? Computed(EntityRecord r) => Product.Wrap(r).Premium;
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var record = EntityRecord.Create(new EntitySchema("Catalogue.Product", [new("id", FieldKind.Id),
            new("value", FieldKind.Int), new("premium", FieldKind.Bool, IsComputed: true)]), new Dictionary<string, object?>(), forCalculation: true);
        Assert.Null(GeneratorTest.Invoke(compilation, "Probe", "Optional", record));
        Assert.Throws<ComputedFieldException>(() => GeneratorTest.Invoke(compilation, "Probe", "Computed", record));
        Assert.DoesNotContain("DeletedAt", string.Join("\n", GeneratorTest.Sources(driver).Values));
        var symbol = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.Product")!;
        Assert.True(symbol.IsReadOnly);
        Assert.All(symbol.GetMembers().OfType<Microsoft.CodeAnalysis.IPropertySymbol>(), p => Assert.Null(p.SetMethod));
    }

    [Fact]
    public void Enum_reads_require_an_exact_declared_name_not_numeric_or_case_insensitive_parsing()
    {
        var (driver, compilation) = GeneratorTest.Run(Model, "public static class Probe { public static object Read(Karu.Extensions.Sdk.EntityRecord r) => Karu.Generated.Catalogue.Product.Wrap(r).Status; }");
        GeneratorTest.Success(driver, compilation);
        var schema = new EntitySchema("Catalogue.Product", [new("status", FieldKind.Enum)]);
        foreach (var invalid in new[] { "active", "1", "Unknown" })
            Assert.Throws<ArgumentException>(() => GeneratorTest.Invoke(compilation, "Probe", "Read",
                EntityRecord.Create(schema, new Dictionary<string, object?> { ["status"] = invalid })));
    }

    internal const string Model = """
        entities:
          Product:
            fields:
              price: { type: decimal, required: true }
              warrantyMonths: { type: int }
              status: { type: enum, values: [Draft, Active], required: true }
              brand: { ref: Brand }
          Brand:
            fields:
              name: { type: string, required: true }
        """;

    [Fact]
    public void Generated_view_executes_over_the_actual_record_without_copying()
    {
        var (driver, compilation) = GeneratorTest.Run(Model, """
            using Karu.Generated.Catalogue;
            using Karu.Extensions.Sdk;
            public static class Probe
            {
                public static bool Read(EntityRecord record)
                {
                    var p = Product.Wrap(record);
                    return object.ReferenceEquals(record, p.Record) && p.Price == 1299.00m
                        && p.WarrantyMonths == null && p.Status == ProductStatus.Active
                        && p.Brand!.Id == 3 && p.Brand.Display == "Lumina"
                        && p.Id == null && Product.EntityName == "Catalogue.Product"
                        && Product.Fields.WarrantyMonths == "warrantyMonths";
                }
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var schema = new EntitySchema("Catalogue.Product", [new("id", FieldKind.Id), new("price", FieldKind.Decimal),
            new("warrantyMonths", FieldKind.Int), new("status", FieldKind.Enum), new("brand", FieldKind.Ref)]);
        var record = EntityRecord.Create(schema, new Dictionary<string, object?>
        { ["price"] = 1299.00m, ["status"] = "Active", ["brand"] = new RecordRef(3, "Lumina") });
        Assert.Equal(true, GeneratorTest.Invoke(compilation, "Probe", "Read", record));
    }
}
