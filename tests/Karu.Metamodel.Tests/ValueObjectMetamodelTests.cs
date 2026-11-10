using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Value objects and value fields in the metamodel (add-children-and-value-objects design D3).</summary>
public class ValueObjectMetamodelTests
{
    static FieldDef Part(string name, FieldType type = FieldType.String, bool required = false, decimal? max = null,
        IReadOnlyList<string>? values = null, string? renamedFrom = null) =>
        new(name, type, Naming.Column(name), Label.ForField("customers", "Address", name), required: required, max: max,
            enumValues: values, enumLabels: values?.Select(v => Label.ForEnumValue("customers", "Address", name, v)).ToArray(),
            renamedFrom: renamedFrom);

    internal static ValueObjectDef Address() => new("customers", "Address",
    [
        Part("line1", required: true, max: 120),
        Part("line2", max: 120),
        Part("city", required: true, max: 80),
        Part("postalCode", required: true, max: 20),
        Part("country", required: true, max: 2),
    ]);

    static FieldDef Billing(bool required = true) =>
        FieldDef.ForValue("billing", Label.ForField("customers", "Customer", "billing"), Address(), required: required);

    static FieldDef Str(string name) => new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", "Customer", name));

    [Fact]
    public void Value_object_has_a_qualified_name_and_its_parts_in_order()
    {
        var vo = Address();
        Assert.Equal("Customers.Address", vo.QualifiedName);
        Assert.Equal(["line1", "line2", "city", "postalCode", "country"], vo.Fields.Select(f => f.Name));
        Assert.Equal("postal_code", vo.Field("postalCode")!.Column);
        Assert.Equal(new Label("customers.Address.postalCode", "Postal code"), vo.Field("postalCode")!.Label);
    }

    [Fact]
    public void Part_columns_are_prefixed_with_the_value_field_column()
    {
        var billing = Billing();
        Assert.Equal(FieldType.Value, billing.Type);
        Assert.Equal("Customers.Address", billing.ValueObject);
        Assert.False(billing.HasColumn);
        Assert.Equal(["billing_line1", "billing_line2", "billing_city", "billing_postal_code", "billing_country"],
            billing.Parts.Select(p => p.Column));
        Assert.Equal(["line1", "line2", "city", "postalCode", "country"], billing.Parts.Select(p => p.Name));
        // Labels come from the value object's part (ui-metadata key <voFeature>.<ValueObject>.<part>).
        Assert.Equal("customers.Address.city", billing.Part("city")!.Label.Key);
        Assert.Equal(120m, billing.Part("line1")!.Max);
        Assert.Null(billing.Part("street"));
    }

    [Fact]
    public void Part_is_required_when_the_field_and_the_part_are_required()
    {
        var required = Billing(required: true);
        Assert.Equal([true, false, true, true, true], required.Parts.Select(p => p.Required));
        var optional = Billing(required: false);
        Assert.All(optional.Parts, p => Assert.False(p.Required));
    }

    [Fact]
    public void Storage_name_of_a_part_is_the_dotted_path()
    {
        var billing = Billing();
        Assert.Equal("billing.line1", billing.StorageName(billing.Parts[0]));
        Assert.Equal("billing.postalCode", billing.StorageName(billing.Part("postalCode")!));
        Assert.Throws<ArgumentException>(() => billing.StorageName(Address().Fields[0]));
        Assert.Throws<ArgumentException>(() => Str("name").StorageName(billing.Parts[0]));
    }

    [Fact]
    public void Columns_expand_a_value_field_in_place()
    {
        var e = new EntityDef("customers", "Customer", [Str("number"), Billing(), Str("email")]);
        Assert.Equal(["id", "deletedAt", "number", "billing", "email"], e.Fields.Select(f => f.Name));
        Assert.Equal(["id", "deleted_at", "number", "billing_line1", "billing_line2", "billing_city", "billing_postal_code",
            "billing_country", "email"], e.Columns.Select(c => c.Column));
        Assert.Same(e.Field("billing")!.Parts[2], e.Columns[5]);
        Assert.Equal("number", e.DisplayField.Name);
    }

    [Fact]
    public void Field_finds_a_part_by_its_storage_name()
    {
        var e = new EntityDef("customers", "Customer", [Str("number"), Billing()]);
        Assert.Same(e.Field("billing")!.Part("city"), e.Field("billing.city"));
        Assert.Equal("billing_postal_code", e.Field("billing.postalCode")!.Column);
        Assert.Null(e.Field("billing.street"));
        Assert.Null(e.Field("number.city"));
        Assert.Null(e.Field("city"));
        Assert.Null(e.Field("billing.city.x"));
    }

    [Fact]
    public void Entities_without_value_fields_keep_their_columns()
    {
        var computed = new FieldDef("score", FieldType.Int, "score", Label.ForField("catalogue", "Product", "score"), computed: "Catalogue.Score");
        var e = new EntityDef("catalogue", "Product", [Str("name"), computed]);
        Assert.Equal(e.Fields.Where(f => f.HasColumn), e.Columns);
        Assert.Equal(["id", "deleted_at", "name"], e.Columns.Select(c => c.Column));
        Assert.All(e.Fields, f => { Assert.Null(f.ValueObject); Assert.Empty(f.Parts); });
    }

    [Fact]
    public void Value_object_refuses_parts_that_are_not_plain_scalars()
    {
        var target = new ReferenceTarget("Customers.Customer", "customers_customer");
        var owner = new FieldDef("owner", FieldType.Ref, "owner_id", Label.ForField("customers", "Address", "owner"), target: target);
        Assert.Throws<ArgumentException>(() => new ValueObjectDef("customers", "Address", [owner]));
        var unique = new FieldDef("code", FieldType.String, "code", Label.ForField("customers", "Address", "code"), unique: true);
        Assert.Throws<ArgumentException>(() => new ValueObjectDef("customers", "Address", [unique]));
        Assert.Throws<ArgumentException>(() => new ValueObjectDef("customers", "Address", []));
        Assert.Throws<ArgumentException>(() => new ValueObjectDef("customers", "Address", [Part("city"), Part("city")]));
    }

    [Fact]
    public void Value_field_needs_a_qualified_value_object_and_prefixed_parts()
    {
        var label = Label.ForField("customers", "Customer", "billing");
        Assert.Throws<ArgumentException>(() => new FieldDef("billing", FieldType.Value, "billing", label));
        Assert.Throws<ArgumentException>(() => new FieldDef("billing", FieldType.Value, "billing", label,
            valueObject: "Address", parts: Billing().Parts));
        Assert.Throws<ArgumentException>(() => new FieldDef("billing", FieldType.Value, "billing", label,
            valueObject: "Customers.Address", parts: Address().Fields));
        Assert.Throws<ArgumentException>(() => new FieldDef("billing", FieldType.Value, "billing", label, unique: true,
            valueObject: "Customers.Address", parts: Billing().Parts));
        Assert.Throws<ArgumentException>(() => new FieldDef("name", FieldType.String, "name", label,
            valueObject: "Customers.Address"));
    }

    [Fact]
    public void Part_keeps_enum_values_and_rename_hint_of_the_value_object()
    {
        var vo = new ValueObjectDef("customers", "Address",
            [Part("kind", FieldType.Enum, values: ["Home", "Office"]), Part("city", renamedFrom: "town")]);
        var field = FieldDef.ForValue("shipping", Label.ForField("customers", "Customer", "shipping"), vo, renamedFrom: "delivery");
        Assert.Equal(["Home", "Office"], field.Part("kind")!.EnumValues);
        Assert.Equal("customers.Address.kind.Home", field.Part("kind")!.EnumLabels[0].Key);
        Assert.Equal("town", field.Part("city")!.RenamedFrom);
        Assert.Equal("delivery", field.RenamedFrom);
        Assert.Equal("shipping_kind", field.Part("kind")!.Column);
    }

    [Fact]
    public void Feature_and_model_list_and_find_value_objects()
    {
        var feature = new FeatureDef("customers", "Customers", [], []) { ValueObjects = [Address()] };
        var model = new AppModel("m", "M", [feature, new FeatureDef("catalogue", "Catalogue", [], [])],
            new DataSourceDef("default", "sqlite", "app.db", null));
        Assert.Equal(["Customers.Address"], model.ValueObjects.Select(v => v.QualifiedName));
        Assert.Equal("Address", model.FindValueObject("Customers.Address")!.Name);
        Assert.Null(model.FindValueObject("Catalogue.Address"));
        Assert.Empty(model.Features[1].ValueObjects);
    }
}
