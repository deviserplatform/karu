using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>add-reference-snapshot group 1: <c>snapshot</c> fields (KARU339, design D1 and D2) and <c>refWhen</c>
/// (KARU340, design D5) at load, and the amended KARU338.</summary>
public sealed class ReferenceSnapshotTests
{
    const string Tax = """
        types:
          TaxClass: { type: enum, values: [Standard, Reduced, Zero] }
        """;

    const string Catalogue = """
        entities:
          Category:
            fields:
              name: { type: string, max: 80, required: true }
              taxClass: Tax.TaxClass
          Product:
            fields:
              sku: { type: string, max: 40, required: true, unique: true }
              name: { type: string, max: 120, required: true }
              price: { type: decimal, precision: 12, scale: 2, min: 0, required: true }
              status: { type: enum, values: [Active, Discontinued], default: Active, required: true }
              category: Category
              note: string?
        """;

    const string Customers = """
        valueObjects:
          Address:
            fields:
              line1: string
              city: { type: string, max: 60, required: true }
        entities:
          Customer:
            fields:
              name: { type: string, max: 100, required: true }
              billing: { value: Address, required: true }
        """;

    const string Sales = """
        entities:
          Order:
            aggregate: true
            fields:
              note: string?
            children:
              lines: { entity: OrderLine, key: product }
          OrderLine:
            fields:
              product: { ref: Catalogue.Product, required: true, refWhen: { status: Active } }
              quantity: { type: int, min: 1, required: true }
              sku: { snapshot: product.sku }
              name: { snapshot: product.name }
              unitPrice: { snapshot: product.price }
              taxClass: { snapshot: product.category.taxClass }
          Invoice:
            fields:
              customer: Customers.Customer?
              customerName: { snapshot: customer.name }
              city: { snapshot: customer.billing.city }
        commands:
          AddOrderItem:
            on: Order
            collection: { name: lines, action: add, fields: [quantity] }
        """;

    static Dictionary<string, string> Features(string sales, string? catalogue = null) =>
        new() { ["tax"] = Tax, ["catalogue"] = catalogue ?? Catalogue, ["customers"] = Customers, ["sales"] = sales };

    static List<Diagnostic> Errors(string sales, string? catalogue = null) =>
        FieldTypeTests.WithModel(Features(sales, catalogue),
            root => ModelLoader.Load(root).Diagnostics.Where(d => d.Severity == Severity.Error).ToList());

    static AppModel Build(string sales, string? catalogue = null) => FieldTypeTests.WithModel(Features(sales, catalogue), root =>
    {
        var result = MetamodelBuilder.Build(root);
        Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
        return result.Model!;
    });

    /// <summary>The one error, with <paramref name="code"/>, on the first line of <paramref name="text"/> containing
    /// <paramref name="marker"/> (the text is the sales feature unless <paramref name="catalogue"/> is given).</summary>
    static string Single(string sales, string code, string marker, string? catalogue = null)
    {
        var errors = Errors(sales, catalogue);
        var d = Assert.Single(errors);
        Assert.Equal(code, d.Code);
        var text = catalogue ?? sales;
        var line = text.Split('\n').ToList().FindIndex(l => l.Contains(marker, StringComparison.Ordinal)) + 1;
        Assert.True(line > 0, $"marker '{marker}' not found");
        Assert.Equal(line, d.Line);
        return d.Message;
    }

    static FieldDef Field(AppModel model, string entity, string field) => model.FindEntity(entity)!.Field(field)!;

    // ---- declaration ----

    [Fact]
    public void Line_snapshots()
    {
        Assert.Empty(Errors(Sales));
        var model = Build(Sales);
        var sku = Field(model, "Sales.OrderLine", "sku");
        var taxClass = Field(model, "Sales.OrderLine", "taxClass");
        Assert.Equal(("product.sku", "product", "sku"), (sku.Snapshot!.Path, sku.Snapshot.Reference, sku.Snapshot.TargetPath));
        Assert.Equal(("product.category.taxClass", "product", "category.taxClass"),
            (taxClass.Snapshot!.Path, taxClass.Snapshot.Reference, taxClass.Snapshot.TargetPath));
        Assert.True(sku.ReadOnly && taxClass.ReadOnly);
        Assert.False(Field(model, "Sales.OrderLine", "quantity").IsSnapshot);
    }

    [Fact]
    public void A_snapshot_takes_the_source_type_and_constraints()
    {
        var model = Build(Sales);
        var sku = Field(model, "Sales.OrderLine", "sku");
        Assert.Equal((FieldType.String, 40m, true, false), (sku.Type, sku.Max, sku.Required, sku.Unique));
        Assert.Equal("sku", sku.Column);
        var price = Field(model, "Sales.OrderLine", "unitPrice");
        Assert.Equal((FieldType.Decimal, 12, 2, 0m, true), (price.Type, price.Precision, price.Scale, price.Min, price.Required));
        Assert.Equal("unit_price", price.Column);
        Assert.Equal(Label.ForField("sales", "OrderLine", "unitPrice"), price.Label);
    }

    [Fact]
    public void A_snapshot_of_a_named_enum_keeps_its_values_and_labels()
    {
        var model = Build(Sales);
        var source = Field(model, "Catalogue.Category", "taxClass");
        var taxClass = Field(model, "Sales.OrderLine", "taxClass");
        Assert.Equal(FieldType.Enum, taxClass.Type);
        Assert.Equal(["Standard", "Reduced", "Zero"], taxClass.EnumValues);
        Assert.Equal(source.EnumLabels, taxClass.EnumLabels);
        Assert.Null(taxClass.Default);
        // product, category and Category's taxClass are required.
        Assert.True(taxClass.Required);
        Assert.Same(source, taxClass.Snapshot!.Source);
    }

    [Fact]
    public void A_snapshot_does_not_copy_unique_default_or_conditions()
    {
        var model = Build(Sales.Replace("sku: { snapshot: product.sku }", "sku: { snapshot: product.sku }\n      state: { snapshot: product.status }"));
        var state = Field(model, "Sales.OrderLine", "state");
        Assert.Equal((FieldType.Enum, (string?)null, true), (state.Type, state.Default, state.Required));
        Assert.False(Field(model, "Sales.OrderLine", "sku").Unique);
    }

    [Fact]
    public void Optional_path()
    {
        var model = Build(Sales);
        var name = Field(model, "Sales.Invoice", "customerName");
        Assert.Equal((FieldType.String, false, 100m), (name.Type, name.Required, name.Max));
    }

    [Fact]
    public void A_snapshot_of_a_value_part()
    {
        var model = Build(Sales.Replace("customer: Customers.Customer?", "customer: Customers.Customer"));
        var city = Field(model, "Sales.Invoice", "city");
        Assert.Equal((FieldType.String, true, 60m, "customer.billing.city"), (city.Type, city.Required, city.Max, city.Snapshot!.Path));
        Assert.Equal("city", city.Column);
    }

    [Fact]
    public void A_snapshot_of_a_snapshot()
    {
        var sales = Sales.Replace("commands:", """
              Shipment:
                fields:
                  invoice: Invoice
                  customerName: { snapshot: invoice.customerName }
            commands:
            """);
        Assert.Empty(Errors(sales));
        var name = Field(Build(sales), "Sales.Shipment", "customerName");
        // invoice is required, but Invoice's customer is optional.
        Assert.Equal((FieldType.String, 100m, false), (name.Type, name.Max, name.Required));
        Assert.True(name.Snapshot!.Source.IsSnapshot);
        Assert.Equal("customer.name", name.Snapshot.Source.Snapshot!.Path);
    }

    [Fact]
    public void A_renamed_snapshot()
    {
        var model = Build(Sales.Replace("sku: { snapshot: product.sku }", "sku: { snapshot: product.sku, renamedFrom: code }"));
        Assert.Equal("code", Field(model, "Sales.OrderLine", "sku").RenamedFrom);
    }

    [Fact]
    public void Path_that_ends_at_a_reference()
    {
        var message = Single(Sales.Replace("name: { snapshot: product.name }", "name: { snapshot: product.category }"),
            Codes.SnapshotField, "product.category }");
        Assert.Contains("ends at a field that is not a reference", message);
    }

    [Fact]
    public void Misspelt_segment()
    {
        var message = Single(Sales.Replace("product.sku", "product.skew"), Codes.SnapshotField, "product.skew");
        Assert.Contains("did you mean 'sku'?", message);
    }

    [Fact]
    public void Path_that_starts_at_a_field_that_is_not_a_reference()
    {
        var message = Single(Sales.Replace("product.name }", "quantity.name }"), Codes.SnapshotField, "quantity.name");
        Assert.Contains("'quantity' is not a reference", message);
    }

    [Fact]
    public void Path_through_a_field_that_is_not_a_reference() =>
        Assert.Contains("'sku' is not a reference",
            Single(Sales.Replace("product.name }", "product.sku.name }"), Codes.SnapshotField, "product.sku.name"));

    [Fact]
    public void Path_from_the_owner_reference() =>
        Assert.Contains("owner reference",
            Single(Sales.Replace("product.name }", "order.note }"), Codes.SnapshotField, "order.note"));

    [Fact]
    public void Path_to_a_whole_value_field() =>
        Assert.Contains("one of its parts",
            Single(Sales.Replace("customer.billing.city", "customer.billing"), Codes.SnapshotField, "customer.billing }"));

    [Fact]
    public void Path_to_a_platform_field() =>
        Assert.Contains("platform field",
            Single(Sales.Replace("product.name }", "product.id }"), Codes.SnapshotField, "product.id"));

    [Fact]
    public void Path_to_a_computed_field_that_is_not_stored()
    {
        var catalogue = Catalogue.Replace("      note: string?", "      note: string?\n      premium: { type: bool, computed: IsPremium }")
            + "\ncontracts:\n  IsPremium: { kind: calculation, input: Product, output: bool }\n";
        var d = Assert.Single(Errors(Sales.Replace("product.name }", "product.premium }"), catalogue));
        Assert.Equal(Codes.SnapshotField, d.Code);
        Assert.Contains("calculated on read", d.Message);
    }

    [Fact]
    public void Snapshot_with_a_type()
    {
        var message = Single(Sales.Replace("sku: { snapshot: product.sku }", "sku: { snapshot: product.sku, type: string }"),
            Codes.SnapshotField, "sku: { snapshot");
        Assert.Contains("takes its type", message);
        Assert.Contains("product.sku", message);
    }

    [Fact]
    public void Snapshot_with_required_or_a_condition()
    {
        var errors = Errors(Sales.Replace("sku: { snapshot: product.sku }", "sku: { snapshot: product.sku, required: true, readonlyWhen: { quantity: 1 } }"));
        Assert.Equal([Codes.SnapshotField, Codes.SnapshotField], errors.Select(e => e.Code));
    }

    // ---- use restrictions ----

    [Fact]
    public void Sets_a_snapshot()
    {
        var sales = Sales + "\n" + """
              Rename:
                on: Invoice
                input: { to: { type: string, max: 100 } }
                sets: { customerName: $input.to }
            """;
        Single(sales, Codes.SnapshotField, "sets: { customerName");
    }

    [Fact]
    public void Snapshot_cycle()
    {
        var sales = Sales.Replace("commands:", """
              A:
                fields:
                  b: B
                  x: { snapshot: b.y }
              B:
                fields:
                  a: A
                  y: { snapshot: a.x }
            commands:
            """);
        var message = Single(sales, Codes.SnapshotField, "x: { snapshot: b.y }");
        Assert.Contains("A.x → B.y → A.x", message);
    }

    [Fact]
    public void A_snapshot_command_input()
    {
        var sales = Sales + "\n" + """
              Note:
                on: Order
                input: { name: { snapshot: customer.name } }
                sets: { note: $input.name }
            """;
        Single(sales, Codes.SnapshotField, "input: { name: { snapshot");
    }

    [Fact]
    public void A_snapshot_owner_field()
    {
        var sales = Sales.Replace("""
                  city: { snapshot: customer.billing.city }
            """, """
                  city: { snapshot: customer.billing.city }
                ownership: { field: customerName }
            """);
        Single(sales, Codes.SnapshotField, "ownership: { field: customerName }");
    }

    [Fact]
    public void A_snapshot_collection_key() =>
        Single(Sales.Replace("key: product }", "key: sku }").Replace("    collection: { name: lines, action: add, fields: [quantity] }\n", "    kind: update\n"),
            Codes.SnapshotField, "key: sku }");

    [Fact]
    public void A_required_snapshot_is_filled_by_the_platform()
    {
        Assert.Empty(Errors(Sales));
        var add = Build(Sales).Commands.Single(c => c.Name == "AddOrderItem");
        Assert.Equal(["product", "quantity"], add.Input.Select(f => f.Name));
    }

    [Fact]
    public void A_collection_command_takes_no_snapshot()
    {
        var add = Build(Sales.Replace(", fields: [quantity]", "")).Commands.Single(c => c.Name == "AddOrderItem");
        Assert.Equal(["product", "quantity"], add.Input.Select(f => f.Name));
        Assert.Contains("a snapshot", Single(Sales.Replace("fields: [quantity]", "fields: [quantity, sku]"), Codes.CollectionCommand, "fields: [quantity, sku]"));
    }

    // ---- reference conditions ----

    [Fact]
    public void Active_products_only()
    {
        var product = Field(Build(Sales), "Sales.OrderLine", "product");
        var condition = Assert.IsType<CondCompare>(product.RefWhen);
        Assert.Equal(("status", CondOp.Eq, (object?)"Active"), (condition.Path, condition.Op, condition.Value));
    }

    [Fact]
    public void A_reference_condition_through_a_reference()
    {
        var product = Field(Build(Sales.Replace("refWhen: { status: Active }", "refWhen: { category.taxClass: Standard }")), "Sales.OrderLine", "product");
        Assert.Equal("category.taxClass", Assert.IsType<CondCompare>(product.RefWhen).Path);
    }

    [Fact]
    public void Unknown_target_field()
    {
        var message = Single(Sales.Replace("refWhen: { status: Active }", "refWhen: { state: Active }"), Codes.ReferenceCondition, "refWhen: { state");
        Assert.Contains("did you mean 'status'?", message);
    }

    [Fact]
    public void Parameter_in_a_reference_condition()
    {
        var message = Single(Sales.Replace("refWhen: { status: Active }", "refWhen: { status: { param: wanted } }"), Codes.ReferenceCondition, "param: wanted");
        Assert.Contains("a reference condition has no parameters", message);
    }

    [Fact]
    public void A_value_the_target_field_does_not_take() =>
        Single(Sales.Replace("refWhen: { status: Active }", "refWhen: { status: Gone }"), Codes.ReferenceCondition, "refWhen: { status: Gone }");

    [Fact]
    public void Reference_condition_on_a_field_that_is_not_a_reference() =>
        Assert.Contains("not a reference",
            Single(Sales.Replace("quantity: { type: int, min: 1, required: true }", "quantity: { type: int, min: 1, required: true, refWhen: { status: Active } }"),
                Codes.ReferenceCondition, "quantity:"));

    [Fact]
    public void Reference_condition_on_a_snapshot() =>
        Single(Sales.Replace("sku: { snapshot: product.sku }", "sku: { snapshot: product.sku, refWhen: { status: Active } }"),
            Codes.ReferenceCondition, "sku: { snapshot");

    [Fact]
    public void Reference_condition_on_a_command_input()
    {
        var sales = Sales + "\n" + """
              Bill:
                on: Invoice
                input: { to: { ref: Customers.Customer, refWhen: { name: Ann } } }
                sets: { customer: $input.to }
            """;
        Single(sales, Codes.ReferenceCondition, "input: { to:");
    }
}
