using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Builds value objects, value fields, aggregates and children from YAML (the customers-valid fixture, a copy of
/// add-children-and-value-objects design D12).</summary>
public class AggregateLoadingTests
{
    static AppModel Build()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "customers-valid"));
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == Severity.Error);
        return build.Model!;
    }

    [Fact]
    public void Address_loads_with_its_parts_in_order()
    {
        var model = Build();
        var feature = Assert.Single(model.Features);
        var address = Assert.Single(feature.ValueObjects);
        Assert.Same(address, model.FindValueObject("Customers.Address"));
        Assert.Equal(("customers", "Address"), (address.Feature, address.Name));
        Assert.Equal(["line1", "line2", "city", "postalCode", "country"], address.Fields.Select(f => f.Name));
        Assert.All(address.Fields, f => Assert.Equal(FieldType.String, f.Type));
        Assert.Equal([true, false, true, true, true], address.Fields.Select(f => f.Required));
        var country = address.Field("country")!;
        Assert.Equal((2m, 2m), (country.Min, country.Max));
        Assert.Equal(new Label("customers.Address.postalCode", "Postal code"), address.Field("postalCode")!.Label);
        Assert.Equal("postal_code", address.Field("postalCode")!.Column);
    }

    [Fact]
    public void Customer_with_addresses()
    {
        var model = Build();
        var customer = model.FindEntity("Customers.Customer")!;
        Assert.True(customer.IsAggregate);
        var addresses = Assert.Single(customer.Children);
        Assert.Equal(("addresses", "Customers.CustomerAddress"), (addresses.Name, addresses.Entity));
        Assert.Equal(new Label("customers.Customer.addresses", "Addresses"), addresses.Label);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Blocked"), addresses.ReadonlyWhen);
        Assert.Null(customer.ReadonlyWhen);

        var child = model.FindEntity("Customers.CustomerAddress")!;
        Assert.True(child.IsChild);
        Assert.False(child.IsAggregate);
        Assert.Equal(new OwnerDef("Customers.Customer", "addresses"), child.Owner);
        Assert.Equal(["id", "deletedAt", "customer", "label", "address", "preferred"], child.Fields.Select(f => f.Name));
        var owner = child.OwnerField!;
        Assert.Equal((FieldType.Ref, "customer_id", "customers_customer", true, true), (owner.Type, owner.Column, owner.Target!.Table, owner.Required, owner.IsPlatform));
        Assert.Equal(["id", "deleted_at", "customer_id", "label", "address_line1", "address_line2", "address_city",
            "address_postal_code", "address_country", "preferred"], child.Columns.Select(c => c.Column));
    }

    [Fact]
    public void Customer_billing_is_a_value_field_with_required_parts()
    {
        var customer = Build().FindEntity("Customers.Customer")!;
        var billing = customer.Field("billing")!;
        Assert.Equal((FieldType.Value, "Customers.Address", true, false), (billing.Type, billing.ValueObject, billing.Required, billing.HasColumn));
        Assert.Equal(new Label("customers.Customer.billing", "Billing"), billing.Label);
        Assert.Equal(["billing_line1", "billing_line2", "billing_city", "billing_postal_code", "billing_country"],
            billing.Parts.Select(p => p.Column));
        Assert.Equal([true, false, true, true, true], billing.Parts.Select(p => p.Required));
        Assert.Equal("customers.Address.city", billing.Part("city")!.Label.Key);
        Assert.Equal(["id", "deleted_at", "number", "name", "email", "segment", "billing_line1", "billing_line2", "billing_city",
            "billing_postal_code", "billing_country", "status", "block_reason"], customer.Columns.Select(c => c.Column));
        // The state machine and commands build as before.
        Assert.True(customer.Field("status")!.ReadOnly);
        Assert.Equal(["BlockCustomer", "UnblockCustomer"], Build().Commands.Select(c => c.Name));
    }

    [Fact]
    public void Optional_value_field_from_a_qualified_name_has_optional_parts()
    {
        var dir = CopyFixture();
        try
        {
            var file = Path.Combine(dir, "features", "customers", "customers.app.yaml");
            File.WriteAllText(file, File.ReadAllText(file).Replace(
                "      billing:     { value: Address, required: true }\n",
                "      billing:     { value: Address, required: true }\n      shipping:    { value: Customers.Address }\n"));
            var build = MetamodelBuilder.Build(dir);
            Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
            var shipping = build.Model!.FindEntity("Customers.Customer")!.Field("shipping")!;
            Assert.Equal("Customers.Address", shipping.ValueObject);
            Assert.All(shipping.Parts, p => Assert.False(p.Required));
            Assert.Equal("shipping_postal_code", shipping.Part("postalCode")!.Column);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Entities_of_other_fixtures_have_no_children_or_value_fields()
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "approval-valid"));
        Assert.False(build.HasErrors);
        Assert.All(build.Model!.Entities, e =>
        {
            Assert.False(e.IsAggregate);
            Assert.False(e.IsChild);
            Assert.Empty(e.Children);
            Assert.DoesNotContain(e.Fields, f => f.Type == FieldType.Value);
        });
        Assert.Empty(build.Model.ValueObjects);
    }

    static string CopyFixture()
    {
        var source = Path.Combine(TestPaths.Fixtures, "customers-valid");
        var dir = Path.Combine(Path.GetTempPath(), "karu-customers-" + Guid.NewGuid().ToString("N"));
        foreach (var f in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dir, Path.GetRelativePath(source, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        return dir;
    }
}
