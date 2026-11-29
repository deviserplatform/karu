using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Named field types and the short field syntax (add-field-types group 1): short and typed fields expand to
/// the long form before every rule, so the metamodel equals the long-form twin; the new codes are positioned.</summary>
public sealed class FieldTypeTests
{
    internal const string Tax = """
        types:
          TaxClass: { type: enum, values: [Standard, Reduced, Special], default: Standard }
          Rate:     { type: decimal, precision: 5, scale: 2, min: 0, max: 100 }
        entities:
          Country:
            fields:
              code: { type: string, max: 2, required: true, unique: true }
        """;

    internal const string Customers = """
        valueObjects:
          Address:
            fields:
              city: string
              zip: string?
              taxClass: Tax.TaxClass?
        entities:
          Customer:
            fields:
              name: { type: string, max: 100, required: true }
              shipping: Address
        """;

    internal const string Sales = """
        types:
          Money:    { type: decimal, precision: 12, scale: 2, min: 0 }
          Quantity: { type: int, min: 1, max: 1000 }
        entities:
          Order:
            fields:
              customer: Customers.Customer
              shipping: Customers.Address
              placedAt: datetime
              total: Money
              price: { type: Money, min: 0.01, required: true }
              taxClass: { type: Tax.TaxClass, default: Reduced }
              rate: Tax.Rate?
              replaces: Order?
              note: string?
        commands:
          Ship:
            on: Order
            input:
              carrier: string
              quantity: Quantity?
            sets:
              note: $input.carrier
        """;

    internal const string LongCustomers = """
        valueObjects:
          Address:
            fields:
              city: { type: string, required: true }
              zip: { type: string, required: false }
              taxClass: { type: enum, values: [Standard, Reduced, Special], default: Standard, required: false }
        entities:
          Customer:
            fields:
              name: { type: string, max: 100, required: true }
              shipping: { value: Address, required: true }
        """;

    internal const string LongSales = """
        entities:
          Order:
            fields:
              customer: { ref: Customers.Customer, required: true }
              shipping: { value: Customers.Address, required: true }
              placedAt: { type: datetime, required: true }
              total: { type: decimal, precision: 12, scale: 2, min: 0, required: true }
              price: { type: decimal, min: 0.01, precision: 12, scale: 2, required: true }
              taxClass: { type: enum, values: [Standard, Reduced, Special], default: Reduced }
              rate: { type: decimal, precision: 5, scale: 2, min: 0, max: 100, required: false }
              replaces: { ref: Order, required: false }
              note: { type: string, required: false }
        commands:
          Ship:
            on: Order
            input:
              carrier: { type: string, required: true }
              quantity: { type: int, min: 1, max: 1000, required: false }
            sets:
              note: $input.carrier
        """;

    /// <summary>Writes a model folder with the given features (folder name to application file) and loads it.
    /// <paramref name="types"/> is the <c>types:</c> section of app.yaml (add-model-format design D5), or null.</summary>
    internal static T WithModel<T>(IReadOnlyDictionary<string, string> features, Func<string, T> use, string? types = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-field-types-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), $"schemaVersion: 1\nname: shop\nfeatures: [{string.Join(", ", features.Keys)}]\n"
                + (types == null ? "" : "types:\n" + types));
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
            foreach (var (name, text) in features)
            {
                Directory.CreateDirectory(Path.Combine(root, "features", name));
                File.WriteAllText(Path.Combine(root, "features", name, name + ".app.yaml"), text);
            }
            return use(root);
        }
        finally { Directory.Delete(root, true); }
    }

    internal static Dictionary<string, string> ShortModel(string? sales = null, string? customers = null, string? tax = null) =>
        new() { ["tax"] = tax ?? Tax, ["customers"] = customers ?? Customers, ["sales"] = sales ?? Sales };

    internal static Dictionary<string, string> LongModel() =>
        new() { ["tax"] = Tax, ["customers"] = LongCustomers, ["sales"] = LongSales };

    static IReadOnlyList<Diagnostic> Diagnostics(Dictionary<string, string> features, string? types = null) =>
        WithModel(features, root => ModelLoader.Load(root).Diagnostics.ToList(), types);

    static AppModel Build(Dictionary<string, string> features, string? types = null) => WithModel(features, root =>
    {
        var result = MetamodelBuilder.Build(root);
        Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
        return result.Model!;
    }, types);

    static string Describe(FieldDef f) =>
        $"{f.Name} {f.Type} req={f.Required} uniq={f.Unique} min={f.Min} max={f.Max} p={f.Precision} s={f.Scale} " +
        $"values=[{string.Join(",", f.EnumValues)}] default={f.Default} target={f.Target?.QualifiedName} vo={f.ValueObject} " +
        $"parts=[{string.Join(";", f.Parts.Select(Describe))}]";

    static List<string> Fields(AppModel model) =>
        [.. model.Entities.SelectMany(e => e.Fields.Select(f => e.QualifiedName + "." + Describe(f))),
         .. model.Features.SelectMany(f => f.Commands).SelectMany(c => c.Input.Select(i => c.QualifiedName + "." + Describe(i)))];

    [Fact]
    public void Short_and_typed_fields_build_the_same_metamodel_as_the_long_form()
    {
        var shortFields = Fields(Build(ShortModel()));
        var longFields = Fields(Build(LongModel()));
        Assert.Equal(longFields, shortFields);
    }

    [Fact]
    public void Short_and_typed_fields_expand_as_designed()
    {
        var order = Build(ShortModel()).Entities.Single(e => e.QualifiedName == "Sales.Order");
        FieldDef Field(string name) => order.Fields.Single(f => f.Name == name);
        Assert.Equal((FieldType.Ref, true, "Customers.Customer"), (Field("customer").Type, Field("customer").Required, Field("customer").Target?.QualifiedName));
        Assert.Equal((FieldType.Ref, false, "Sales.Order"), (Field("replaces").Type, Field("replaces").Required, Field("replaces").Target?.QualifiedName));
        Assert.Equal(("Customers.Address", true), (Field("shipping").ValueObject, Field("shipping").Required));
        Assert.Equal((FieldType.DateTime, true), (Field("placedAt").Type, Field("placedAt").Required));
        Assert.Equal((FieldType.Decimal, true, 12, 2, 0m), (Field("total").Type, Field("total").Required, Field("total").Precision, Field("total").Scale, Field("total").Min));
        Assert.Equal(0.01m, Field("price").Min);
        Assert.Equal((FieldType.Enum, "Reduced", false), (Field("taxClass").Type, Field("taxClass").Default, Field("taxClass").Required));
        Assert.Equal(["Standard", "Reduced", "Special"], Field("taxClass").EnumValues);
        Assert.Equal((false, 100m), (Field("rate").Required, Field("rate").Max));
    }

    [Fact]
    public void Existing_long_form_model_loads_without_diagnostics() =>
        Assert.Empty(Diagnostics(LongModel()));

    [Fact]
    public void Short_form_model_loads_without_diagnostics() =>
        Assert.Empty(Diagnostics(ShortModel()));

    static Diagnostic Single(Dictionary<string, string> features, string? types = null)
    {
        var all = Diagnostics(features, types);
        return Assert.Single(all);
    }

    [Fact]
    public void Unknown_short_name_is_one_error_at_the_name_with_a_suggestion()
    {
        var d = Single(ShortModel(Sales.Replace("total: Money", "total: Mony")));
        Assert.Equal(Codes.TypeUnresolved, d.Code);
        Assert.EndsWith("sales.app.yaml", d.File);
        Assert.Equal((10, 14), (d.Line, d.Col));
        Assert.Equal("field 'total' names 'Mony', but that is not a built-in type, a named type, an entity or a value object of feature 'Sales'; did you mean 'Money'?", d.Message);
    }

    [Fact]
    public void Unknown_feature_in_a_short_name_is_reported()
    {
        var d = Single(ShortModel(Sales.Replace("rate: Tax.Rate?", "rate: Taxes.Rate?")));
        Assert.Equal(Codes.TypeUnresolved, d.Code);
        Assert.Equal("field 'rate' names 'Taxes.Rate', but there is no feature 'Taxes'; did you mean 'Tax.Rate'?", d.Message);
    }

    [Fact]
    public void Unknown_long_form_type_name_is_one_error_at_the_type()
    {
        var d = Single(ShortModel(Sales.Replace("{ type: Money, min: 0.01, required: true }", "{ type: Monie, min: 0.01, required: true }")));
        Assert.Equal(Codes.TypeUnresolved, d.Code);
        Assert.Equal((11, 22), (d.Line, d.Col));
        Assert.Equal("field 'price' names 'Monie', but that is not a built-in type or a named type of feature 'Sales'; did you mean 'Money'?", d.Message);
    }

    [Fact]
    public void Long_form_type_naming_an_entity_points_to_ref()
    {
        var d = Single(ShortModel(Sales.Replace("customer: Customers.Customer", "customer: { type: Customers.Customer }")));
        Assert.Equal(Codes.TypeUnresolved, d.Code);
        Assert.Equal("field 'customer' has type 'Customers.Customer', but 'Customers.Customer' is an entity, not a type; write ref: Customers.Customer, or the short form customer: Customers.Customer", d.Message);
    }

    [Fact]
    public void Widening_a_bound_is_an_error_at_the_key()
    {
        var d = Single(ShortModel(Sales.Replace("quantity: Quantity?", "quantity: { type: Quantity, max: 5000 }")));
        Assert.Equal(Codes.TypeFieldOverride, d.Code);
        Assert.Equal((21, 35), (d.Line, d.Col));
        Assert.Equal("field 'quantity' may only narrow the maximum 1000 of type 'Quantity', but max: 5000 widens it", d.Message);
    }

    [Fact]
    public void Lowering_a_minimum_is_an_error_at_the_key()
    {
        var d = Single(ShortModel(Sales.Replace("{ type: Money, min: 0.01, required: true }", "{ type: Money, min: -1, required: true }")));
        Assert.Equal(Codes.TypeFieldOverride, d.Code);
        Assert.Equal("field 'price' may only narrow the minimum 0 of type 'Money', but min: -1 widens it", d.Message);
    }

    [Theory]
    [InlineData("scale: 4")]
    [InlineData("precision: 12")]
    public void A_fixed_key_at_the_field_is_an_error_even_when_equal(string key)
    {
        var d = Single(ShortModel(Sales.Replace("{ type: Money, min: 0.01, required: true }", "{ type: Money, " + key + " }")));
        Assert.Equal(Codes.TypeFieldOverride, d.Code);
        Assert.Equal($"'{key[..key.IndexOf(':')]}' is fixed by type 'Money' for every field that uses it; remove it from 'price', or declare another type", d.Message);
    }

    [Fact]
    public void Values_are_fixed_by_an_enum_type()
    {
        var d = Single(ShortModel(Sales.Replace("{ type: Tax.TaxClass, default: Reduced }", "{ type: Tax.TaxClass, values: [Standard] }")));
        Assert.Equal(Codes.TypeFieldOverride, d.Code);
    }

    [Fact]
    public void An_enum_default_outside_the_types_values_is_reported_at_the_field()
    {
        var d = Single(ShortModel(Sales.Replace("{ type: Tax.TaxClass, default: Reduced }", "{ type: Tax.TaxClass, default: Zero }")));
        Assert.Equal(Codes.DefaultValue, d.Code);
        Assert.Equal((12, 48), (d.Line, d.Col));
    }

    [Fact]
    public void A_type_with_an_entitys_name_is_a_clash()
    {
        var d = Single(ShortModel(Sales.Replace("  Quantity: { type: int, min: 1, max: 1000 }", "  Quantity: { type: int, min: 1, max: 1000 }\n  Order: { type: string }")));
        Assert.Equal(Codes.TypeNameClash, d.Code);
        Assert.Equal((4, 3), (d.Line, d.Col));
        Assert.Equal("type 'Order' has the name of an entity of feature 'Sales', so a short field 'Order' could mean either; rename the type", d.Message);
    }

    [Fact]
    public void A_broken_type_is_reported_once_at_the_type()
    {
        var d = Single(ShortModel(Sales.Replace("{ type: decimal, precision: 12, scale: 2, min: 0 }", "{ type: decimal, precision: 4, scale: 5, min: 0 }")));
        Assert.Equal(Codes.ScaleExceedsPrecision, d.Code);
        Assert.Equal(2, d.Line);
    }

    [Fact]
    public void A_value_object_part_cannot_name_an_entity()
    {
        var d = Single(ShortModel(customers: Customers.Replace("zip: string?", "zip: Customer?")));
        Assert.Equal(Codes.TypeUnresolved, d.Code);
        Assert.Equal("part 'zip' names the entity 'Customer', but a value-object part must be a built-in type or a named type", d.Message);
    }

    [Fact]
    public void A_short_field_that_is_not_a_name_is_a_schema_error()
    {
        var d = Single(ShortModel(Sales.Replace("placedAt: datetime", "placedAt: 3")));
        Assert.Equal(Codes.WrongType, d.Code);
        Assert.Equal("field 'placedAt' of entity 'Order' must be a type name (string, Money, Customers.Customer, or Order? for optional) or a block of keys, but is 3", d.Message);
    }

    [Fact]
    public void A_lowercase_unknown_short_name_lists_the_forms()
    {
        var d = Single(ShortModel(Sales.Replace("placedAt: datetime", "placedAt: timestamp")));
        Assert.Equal(Codes.WrongType, d.Code);
        Assert.EndsWith("or a block of keys, but is 'timestamp'", d.Message);
    }

    [Fact]
    public void A_type_cannot_hold_per_field_keys()
    {
        var all = Diagnostics(ShortModel(Sales.Replace("{ type: int, min: 1, max: 1000 }", "{ type: int, min: 1, max: 1000, required: true }")));
        Assert.Contains(all, d => d.Code == Codes.UnknownKey && d.Message.StartsWith("unknown key 'required'"));
    }

    // ---- add-model-format group 1: application-wide types in app.yaml (design D5) ----

    const string AppMoney = "  Money: { type: decimal, precision: 12, scale: 2, min: 0 }\n";

    /// <summary>The short-form model with Money moved from the sales feature to app.yaml.</summary>
    static Dictionary<string, string> AppTypeModel(string? sales = null) =>
        ShortModel(sales ?? Sales.Replace("  Money:    { type: decimal, precision: 12, scale: 2, min: 0 }\n", ""));

    [Fact]
    public void An_application_type_builds_the_same_metamodel_as_a_feature_type() =>
        Assert.Equal(Fields(Build(ShortModel())), Fields(Build(AppTypeModel(), AppMoney)));

    [Fact]
    public void Money_for_every_feature()
    {
        var customers = Customers.Replace("shipping: Address", "shipping: Address\n      credit: Money?\n      limit: { type: Money, max: 5000 }");
        var model = WithModel(ShortModel(Sales.Replace("  Money:    { type: decimal, precision: 12, scale: 2, min: 0 }\n", ""), customers), root =>
        {
            var result = MetamodelBuilder.Build(root);
            Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
            return result.Model!;
        }, AppMoney);
        var total = model.Entities.Single(e => e.QualifiedName == "Sales.Order").Fields.Single(f => f.Name == "total");
        Assert.Equal((FieldType.Decimal, true, 12, 2, 0m), (total.Type, total.Required, total.Precision, total.Scale, total.Min));
        var customer = model.Entities.Single(e => e.QualifiedName == "Customers.Customer");
        Assert.False(customer.Fields.Single(f => f.Name == "credit").Required);
        Assert.Equal(5000m, customer.Fields.Single(f => f.Name == "limit").Max);
    }

    [Fact]
    public void A_clash_with_an_application_type_is_reported_at_the_feature_type()
    {
        var d = Single(ShortModel(), AppMoney);
        Assert.Equal(Codes.TypeNameClash, d.Code);
        Assert.Equal(("features/sales/sales.app.yaml", 2, 3), (d.File, d.Line, d.Col));
        Assert.Equal("type 'Money' of feature 'Sales' has the name of the application type 'Money' in app.yaml, so 'Money' could mean either; " +
            "rename the type, or use the application type", d.Message);
    }

    [Fact]
    public void An_entity_or_value_object_named_like_an_application_type_is_a_clash()
    {
        var all = Diagnostics(AppTypeModel(), AppMoney + "  Order: { type: string }\n  Address: { type: string }\n");
        Assert.Equal(2, all.Count);
        Assert.All(all, d => Assert.Equal(Codes.TypeNameClash, d.Code));
        Assert.Contains(all, d => d.File == "features/sales/sales.app.yaml" && d.Message.StartsWith("entity 'Order' of feature 'Sales'"));
        Assert.Contains(all, d => d.File == "features/customers/customers.app.yaml" && d.Message.StartsWith("value object 'Address' of feature 'Customers'"));
    }

    [Fact]
    public void An_application_type_is_not_reached_through_a_feature_prefix()
    {
        var d = Single(AppTypeModel(Sales.Replace("  Money:    { type: decimal, precision: 12, scale: 2, min: 0 }\n", "").Replace("total: Money", "total: Tax.Money")), AppMoney);
        Assert.Equal(Codes.TypeUnresolved, d.Code);
    }

    [Fact]
    public void A_misspelt_application_type_is_suggested()
    {
        var d = Single(AppTypeModel(Sales.Replace("  Money:    { type: decimal, precision: 12, scale: 2, min: 0 }\n", "").Replace("total: Money", "total: Mony")), AppMoney);
        Assert.Equal(Codes.TypeUnresolved, d.Code);
        Assert.EndsWith("did you mean 'Money'?", d.Message);
    }

    [Fact]
    public void A_broken_application_type_is_reported_once_in_app_yaml()
    {
        var d = Single(AppTypeModel(), "  Money: { type: decimal, precision: 4, scale: 5, min: 0 }\n");
        Assert.Equal(Codes.ScaleExceedsPrecision, d.Code);
        Assert.Equal("app.yaml", d.File);
    }

    [Fact]
    public void An_application_type_follows_the_manifest_schema()
    {
        var d = Single(AppTypeModel(), AppMoney + "  Count: { type: int, required: true }\n");
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal("app.yaml", d.File);
    }
}
